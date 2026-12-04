using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PingWatch.Application.Checks;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Checks;

// The worker serves every account and has no tenant, so each query ignores the filters on purpose.
internal sealed class CheckStore(PingWatchDbContext db, IOptions<CheckLimitOptions> limits) : ICheckStore
{
    // Scheduled load per host stays a little under the cap, leaving room for retries.
    private const double CapHeadroom = 0.9;

    public async Task<IReadOnlyList<CheckJob>> ClaimDueAsync(
        int limit, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var freeMinimum = Plans.Free.MinIntervalSec;
        var starterMinimum = Plans.Starter.MinIntervalSec;
        var proMinimum = Plans.Pro.MinIntervalSec;

        var hostBudget = limits.Value.PerHostPerMinute * CapHeadroom;

        // Missed heartbeats first. Nothing is fetched to check one, so no host cap applies. A job that
        // runs every so often is due only after a first ping, since before that there is no deadline
        // to miss. One that runs at set times has a deadline from the start.
        var missed = await db.Monitors
            .FromSql($$"""
                WITH due AS (
                    SELECT m.id,
                           GREATEST(
                               m.interval_sec,
                               CASE a.plan
                                   WHEN 'pro' THEN {{proMinimum}}
                                   WHEN 'starter' THEN {{starterMinimum}}
                                   ELSE {{freeMinimum}}
                               END) AS every_sec
                    FROM monitors AS m
                    JOIN accounts AS a ON a.id = m.account_id
                    WHERE m.type = 'heartbeat' AND (m.last_ping_at IS NOT NULL OR m.schedule_minutes IS NOT NULL)
                      AND m.next_check_at <= {{now}} AND m.status <> 'paused'
                    ORDER BY m.next_check_at
                    LIMIT {{limit}}
                    FOR UPDATE OF m SKIP LOCKED
                )
                UPDATE monitors AS m
                SET next_check_at = {{now}} + make_interval(secs => due.every_sec::double precision)
                FROM due
                WHERE m.id = due.id
                RETURNING m.*
                """)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var room = limit - missed.Count;
        if (room <= 0)
        {
            return [.. missed.Select(CheckJob.From)];
        }


        // One statement: lock the due rows, skipping ones another worker holds, and reschedule them.
        // "OF m" leaves accounts unlocked. The plan's minimum interval still applies after a downgrade.
        // When the monitors of one host ask for more checks than the per-host cap allows, the budget
        // is shared equally between accounts: one that asks for less than its share isn't slowed, and
        // what it leaves goes to the others. So nobody can slow someone else's monitoring of a site
        // just by adding monitors. An account over its share has those intervals stretched equally.
        // The target expression must group hosts like TargetRateLimiter.HostKey.
        // ponytail: reads every active monitor each cycle; store the target in a column if that gets slow.
        var monitors = await db.Monitors
            .FromSql($$"""
                WITH active AS (
                    SELECT m.id,
                           m.account_id,
                           COALESCE(
                               regexp_replace(
                                   rtrim(lower(COALESCE(
                                       m.host, substring(m.url FROM '^[A-Za-z]+://(\[[^]]*\]|[^/?#:]+)'))), '.'),
                                   '^www\.', ''),
                               m.id::text) AS target,
                           GREATEST(
                               m.interval_sec,
                               CASE a.plan
                                   WHEN 'pro' THEN {{proMinimum}}
                                   WHEN 'starter' THEN {{starterMinimum}}
                                   ELSE {{freeMinimum}}
                               END) AS every_sec
                    FROM monitors AS m
                    JOIN accounts AS a ON a.id = m.account_id
                    WHERE m.status <> 'paused' AND m.type <> 'heartbeat'
                ),
                demand AS (
                    SELECT target, account_id, sum(60.0 / every_sec) AS per_minute
                    FROM active
                    GROUP BY target, account_id
                ),
                -- Max-min fair share: going from the smallest demand up, what each account would
                -- get if the budget still left were split equally among it and all larger ones.
                shares AS (
                    SELECT target,
                           per_minute,
                           ({{hostBudget}}::numeric - COALESCE(sum(per_minute) OVER (
                                   PARTITION BY target ORDER BY per_minute, account_id
                                   ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0))
                           / count(*) OVER (
                                   PARTITION BY target ORDER BY per_minute, account_id
                                   ROWS BETWEEN CURRENT ROW AND UNBOUNDED FOLLOWING) AS share
                    FROM demand
                ),
                -- The limit is the share at the first account that wants more than it. Later values
                -- only get smaller, hence max. No row means the host is within its budget.
                limits AS (
                    SELECT target, max(share) AS per_account
                    FROM shares
                    WHERE per_minute > share
                    GROUP BY target
                ),
                due AS (
                    SELECT m.id, active.account_id, active.target, active.every_sec
                    FROM monitors AS m
                    JOIN active ON active.id = m.id
                    WHERE m.next_check_at <= {{now}} AND m.status <> 'paused'
                    ORDER BY m.next_check_at
                    LIMIT {{room}}
                    FOR UPDATE OF m SKIP LOCKED
                )
                UPDATE monitors AS m
                SET next_check_at = {{now}} + make_interval(secs => (
                        due.every_sec * CASE
                            -- Hourly or rarer checks add almost no load, so they are never delayed.
                            WHEN due.every_sec >= 3600 THEN 1
                            -- 1 when there is no limit: GREATEST ignores the NULL.
                            ELSE GREATEST(1, demand.per_minute / limits.per_account)
                        END)::double precision)
                FROM due
                JOIN demand ON demand.target = due.target AND demand.account_id = due.account_id
                LEFT JOIN limits ON limits.target = due.target
                WHERE m.id = due.id
                RETURNING m.*
                """)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return [.. missed.Concat(monitors).Select(CheckJob.From)];
    }

    public Task<Guid?> FindHeartbeatIdAsync(string token, CancellationToken cancellationToken) =>
        db.Monitors.IgnoreQueryFilters()
            .Where(m => m.HeartbeatToken == token && m.Type == MonitorType.Heartbeat)
            .Select(m => (Guid?)m.Id)
            .SingleOrDefaultAsync(cancellationToken);

    public Task DeferAsync(Guid monitorId, DateTimeOffset until, CancellationToken cancellationToken) =>
        db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Id == monitorId && m.Status != MonitorStatus.Paused)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.NextCheckAt, until), cancellationToken);

    public async Task<T> WithMonitorLockAsync<T>(
        Guid monitorId, Func<UptimeMonitor?, Task<T>> action, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var locked = await db.Monitors
            .FromSql($"SELECT * FROM monitors WHERE id = {monitorId} FOR NO KEY UPDATE")
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);

        var result = await action(locked.SingleOrDefault());
        await transaction.CommitAsync(cancellationToken);

        return result;
    }

    public Task<Incident?> FindOpenIncidentAsync(Guid monitorId, CancellationToken cancellationToken) =>
        db.Incidents.IgnoreQueryFilters()
            .SingleOrDefaultAsync(i => i.MonitorId == monitorId && i.ResolvedAt == null, cancellationToken);

    public void Add(CheckResult result) => db.CheckResults.Add(result);

    public void Add(Incident incident) => db.Incidents.Add(incident);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

using Microsoft.EntityFrameworkCore;
using PingWatch.Application.Alerts;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Alerts;

// The worker serves every account and has no tenant, so each query ignores the filters on purpose.
internal sealed class AlertStore(PingWatchDbContext db) : IAlertStore
{
    public async Task<IReadOnlyList<Guid>> LinkedChannelsAsync(
        Guid monitorId, CancellationToken cancellationToken) =>
        await db.MonitorChannels.IgnoreQueryFilters()
            .Where(l => l.MonitorId == monitorId)
            .Select(l => l.ChannelId)
            .ToListAsync(cancellationToken);

    public async Task<int> EnqueueAsync(
        IReadOnlyCollection<AlertDelivery> deliveries, CancellationToken cancellationToken)
    {
        var added = 0;

        // Raw SQL for ON CONFLICT: a duplicate must be skipped without failing the transaction
        // that the caller's incident is part of. It runs inside that transaction, if there is one.
        foreach (var d in deliveries)
        {
            var kind = SnakeCaseEnum.ToText(d.Kind);
            var status = SnakeCaseEnum.ToText(d.Status);

            added += await db.Database.ExecuteSqlAsync(
                $"""
                INSERT INTO alert_queue (
                    id, account_id, monitor_id, incident_id, channel_id, kind, dedupe_key,
                    ssl_expires_at, ssl_days_left, status, attempts, next_attempt_at, created_at)
                VALUES (
                    {d.Id}, {d.AccountId}, {d.MonitorId}, {d.IncidentId}, {d.ChannelId}, {kind}, {d.DedupeKey},
                    {d.SslExpiresAt}, {d.SslDaysLeft}, {status}, {d.Attempts}, {d.NextAttemptAt}, {d.CreatedAt})
                ON CONFLICT (channel_id, dedupe_key) DO NOTHING
                """,
                cancellationToken);
        }

        return added;
    }

    // ponytail: returns every old open incident on each call, and C# decides which are due.
    // Move the "last alert over an hour ago" test into SQL if there are ever thousands.
    public async Task<IReadOnlyList<ReminderCandidate>> ReminderCandidatesAsync(
        DateTimeOffset startedBefore, CancellationToken cancellationToken)
    {
        var query =
            from incident in db.Incidents.IgnoreQueryFilters()
            join monitor in db.Monitors on incident.MonitorId equals monitor.Id
            join link in db.MonitorChannels on monitor.Id equals link.MonitorId
            join channel in db.AlertChannels on link.ChannelId equals channel.Id
            where incident.ResolvedAt == null
                && incident.StartedAt <= startedBefore
                && monitor.Status != MonitorStatus.Paused
                && channel.SendReminders
            select new ReminderCandidate(
                incident.AccountId,
                monitor.Id,
                channel.Id,
                incident.Id,
                incident.StartedAt,
                db.AlertQueue
                    .Where(d => d.IncidentId == incident.Id
                        && d.ChannelId == channel.Id
                        && (d.Kind == DeliveryKind.Down || d.Kind == DeliveryKind.Reminder))
                    .Max(d => (DateTimeOffset?)d.CreatedAt));

        return await query.ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<AlertDelivery>> ClaimDueAsync(
        int limit, int perAccount, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken)
    {
        var leasedUntil = now + lease;

        // "slot" is the place a delivery would take among its account's sends in flight. Ordering
        // by it first serves accounts in turn, however large one account's backlog is.
        // The locking query repeats the conditions, because another worker may have got there first.
        return await db.AlertQueue
            .FromSql($"""
                WITH due AS (
                    SELECT q.id, q.account_id, q.next_attempt_at, q.created_at
                    FROM alert_queue AS q
                    WHERE q.status = 'pending'
                      AND q.next_attempt_at <= {now}
                      AND (q.leased_until IS NULL OR q.leased_until <= {now})
                      AND NOT EXISTS (
                          SELECT 1 FROM alert_queue AS earlier
                          WHERE earlier.incident_id = q.incident_id
                            AND earlier.channel_id = q.channel_id
                            AND earlier.status = 'pending'
                            AND (earlier.created_at, earlier.id) < (q.created_at, q.id))
                ),
                in_flight AS (
                    SELECT account_id, count(*) AS sending
                    FROM alert_queue
                    WHERE status = 'pending' AND leased_until > {now}
                    GROUP BY account_id
                ),
                ranked AS (
                    SELECT due.id, due.next_attempt_at,
                           COALESCE(in_flight.sending, 0) + row_number() OVER (
                               PARTITION BY due.account_id
                               ORDER BY due.next_attempt_at, due.created_at, due.id) AS slot
                    FROM due
                    LEFT JOIN in_flight ON in_flight.account_id = due.account_id
                ),
                picked AS (
                    SELECT q.id
                    FROM alert_queue AS q
                    JOIN ranked ON ranked.id = q.id
                    WHERE ranked.slot <= {perAccount}
                      AND q.status = 'pending'
                      AND q.next_attempt_at <= {now}
                      AND (q.leased_until IS NULL OR q.leased_until <= {now})
                    ORDER BY ranked.slot, ranked.next_attempt_at
                    LIMIT {limit}
                    FOR UPDATE OF q SKIP LOCKED
                )
                UPDATE alert_queue AS q
                SET leased_until = {leasedUntil}
                FROM picked
                WHERE q.id = picked.id
                RETURNING q.*
                """)
            .IgnoreQueryFilters()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<DeliveryContext?> LoadContextAsync(
        AlertDelivery delivery, CancellationToken cancellationToken)
    {
        var channel = await db.AlertChannels.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.Id == delivery.ChannelId && c.AccountId == delivery.AccountId, cancellationToken);
        var monitor = await db.Monitors.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(
                m => m.Id == delivery.MonitorId && m.AccountId == delivery.AccountId, cancellationToken);
        if (channel is null || monitor is null)
        {
            return null;
        }

        var incident = delivery.IncidentId is null
            ? null
            : await db.Incidents.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(i => i.Id == delivery.IncidentId, cancellationToken);
        var account = await db.Accounts.IgnoreQueryFilters()
            .Where(a => a.Id == delivery.AccountId)
            .Select(a => new { a.Plan, a.TimeZone })
            .SingleAsync(cancellationToken);
        var isLinked = await db.MonitorChannels.IgnoreQueryFilters()
            .AnyAsync(l => l.MonitorId == monitor.Id && l.ChannelId == channel.Id, cancellationToken);

        return new DeliveryContext(channel, monitor, incident, account.Plan, isLinked, account.TimeZone);
    }

    public Task CancelAsync(Guid deliveryId, CancellationToken cancellationToken) =>
        db.AlertQueue.IgnoreQueryFilters()
            .Where(d => d.Id == deliveryId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.Status, DeliveryStatus.Cancelled)
                    .SetProperty(d => d.LeasedUntil, (DateTimeOffset?)null),
                cancellationToken);

    public async Task RecordAttemptAsync(
        Guid deliveryId, DeliveryStatus status, int attempts, DateTimeOffset nextAttemptAt, AlertLogEntry log,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Updating first also locks the row, so a cascade delete can't remove what the log refers to.
        var updated = await db.AlertQueue.IgnoreQueryFilters()
            .Where(d => d.Id == deliveryId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(d => d.Status, status)
                    .SetProperty(d => d.Attempts, attempts)
                    .SetProperty(d => d.NextAttemptAt, nextAttemptAt)
                    .SetProperty(d => d.LeasedUntil, (DateTimeOffset?)null),
                cancellationToken);
        if (updated == 0)
        {
            return;
        }

        db.AlertLog.Add(log);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
using Microsoft.EntityFrameworkCore;
using PingWatch.Application.StatusPages;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.StatusPages;

// Visitors are anonymous, so the global query filters would match nothing. They are switched
// off here, and every query after FindAsync MUST filter on the page's account itself.
internal sealed class PublicStatusReader(PingWatchDbContext db) : IPublicStatusReader
{
    public Task<PublishedPage?> FindAsync(string slug, CancellationToken cancellationToken) =>
        db.StatusPages.IgnoreQueryFilters()
            .Where(p => p.Slug == slug && p.IsPublic)
            .Select(p => new PublishedPage(p.Id, p.AccountId, p.Title, p.LogoUrl))
            .SingleOrDefaultAsync(cancellationToken);
    
    // The plans whose accounts may use a domain of their own.
    private static readonly PlanTier[] PlansWithCustomDomain =
        [.. Enum.GetValues<PlanTier>().Where(tier => Plans.For(tier).AllowsCustomDomain)];

    public Task<PublishedPage?> FindByDomainAsync(string domain, CancellationToken cancellationToken) =>
        // The plan is checked here, so a downgraded account's domain stops being served at once.
        db.StatusPages.IgnoreQueryFilters()
            .Where(p => p.CustomDomain == domain && p.IsPublic
                && db.Accounts.Any(a => a.Id == p.AccountId && PlansWithCustomDomain.Contains(a.Plan)))
            .Select(p => new PublishedPage(p.Id, p.AccountId, p.Title, p.LogoUrl))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<PublishedMonitor>> MonitorsAsync(
        PublishedPage page, CancellationToken cancellationToken)
    {
        // IgnoreQueryFilters covers the whole query, the join included.
        var query =
            from item in db.StatusPageMonitors.IgnoreQueryFilters()
            join monitor in db.Monitors on item.MonitorId equals monitor.Id
            where item.StatusPageId == page.Id
                && item.AccountId == page.AccountId
                && monitor.AccountId == page.AccountId
            orderby item.SortOrder, item.MonitorId
            select new PublishedMonitor(monitor.Id, item.DisplayName ?? monitor.Name, monitor.Status);

        return await query.ToListAsync(cancellationToken);
    }

    // ponytail: counts two days of raw results for each monitor on every miss of the 30 s cache.
    // If big pages get slow, roll yesterday up sooner or keep running totals for today.
    public async Task<IReadOnlyList<MonitorDay>> DaysAsync(
        PublishedPage page, IReadOnlyCollection<Guid> monitorIds, DateOnly from, DateOnly rawFrom,
        CancellationToken cancellationToken)
    {
        if (monitorIds.Count == 0)
        {
            return [];
        }

        var ids = monitorIds.ToArray();

        var rolledUp = await db.DailyStats.IgnoreQueryFilters()
            .Where(d => d.AccountId == page.AccountId && ids.Contains(d.MonitorId)
                && d.Date >= from && d.Date < rawFrom)
            .Select(d => new MonitorDay(d.MonitorId, d.Date, d.Checks, d.Failures))
            .ToListAsync(cancellationToken);

        var rawStart = new DateTimeOffset(rawFrom.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        // Raw SQL bypasses the global query filters, so account_id MUST stay in this WHERE clause.
        var recent = await db.Database
            .SqlQuery<DayRow>($"""
                SELECT monitor_id,
                       (checked_at AT TIME ZONE 'UTC')::date AS date,
                       count(*)::int AS checks,
                       (count(*) FILTER (WHERE NOT is_up))::int AS failures
                FROM check_results
                WHERE account_id = {page.AccountId} AND monitor_id = ANY({ids})
                  AND checked_at >= {rawStart}
                GROUP BY 1, 2
                """)
            .ToListAsync(cancellationToken);

        return [.. rolledUp, .. recent.Select(r => new MonitorDay(r.MonitorId, r.Date, r.Checks, r.Failures))];
    }

    public async Task<IReadOnlyList<PublishedIncident>> IncidentsAsync(
        PublishedPage page, IReadOnlyCollection<Guid> monitorIds, DateTimeOffset since, int take,
        CancellationToken cancellationToken)
    {
        if (monitorIds.Count == 0)
        {
            return [];
        }

        return await db.Incidents.IgnoreQueryFilters()
            .Where(i => i.AccountId == page.AccountId && monitorIds.Contains(i.MonitorId)
                && (i.ResolvedAt == null || i.ResolvedAt >= since))
            // An old outage that is still going must not be pushed off the list.
            .OrderByDescending(i => i.ResolvedAt == null)
            .ThenByDescending(i => i.StartedAt)
            .Take(take)
            .Select(i => new PublishedIncident(i.MonitorId, i.StartedAt, i.ResolvedAt, i.DurationSec))
            .ToListAsync(cancellationToken);
    }

    private sealed class DayRow
    {
        public Guid MonitorId { get; init; }
        public DateOnly Date { get; init; }
        public int Checks { get; init; }
        public int Failures { get; init; }
    }
}
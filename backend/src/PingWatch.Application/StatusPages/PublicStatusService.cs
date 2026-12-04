using PingWatch.Domain;

namespace PingWatch.Application.StatusPages;

public sealed record PublishedPage(Guid Id, Guid AccountId, string Title, string? LogoUrl);

public sealed record PublishedMonitor(Guid MonitorId, string Name, MonitorStatus Status);

public sealed record MonitorDay(Guid MonitorId, DateOnly Date, int Checks, int Failures);

public sealed record PublishedIncident(
    Guid MonitorId, DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt, int? DurationSec);

/// <summary>
/// For anonymous visitors, so there is no tenant to filter by. Every method that takes a
/// page must stay inside that page's account.
/// </summary>
public interface IPublicStatusReader
{
    /// <summary>Published pages only.</summary>
    Task<PublishedPage?> FindAsync(string slug, CancellationToken cancellationToken);

    /// <summary>
    /// Published pages with this custom domain, whose account is on a plan that includes one.
    /// </summary>
    Task<PublishedPage?> FindByDomainAsync(string domain, CancellationToken cancellationToken);

    /// <summary>In page order, named as the page should show them.</summary>
    Task<IReadOnlyList<PublishedMonitor>> MonitorsAsync(PublishedPage page, CancellationToken cancellationToken);

    /// <summary>
    /// One row per monitor per UTC day that has checks, from <paramref name="from"/>.
    /// Days before <paramref name="rawFrom"/> come from daily_stats, the rest from raw results.
    /// </summary>
    Task<IReadOnlyList<MonitorDay>> DaysAsync(
        PublishedPage page, IReadOnlyCollection<Guid> monitorIds, DateOnly from, DateOnly rawFrom,
        CancellationToken cancellationToken);

    /// <summary>Open ones, then those resolved since <paramref name="since"/>, newest first.</summary>
    Task<IReadOnlyList<PublishedIncident>> IncidentsAsync(
        PublishedPage page, IReadOnlyCollection<Guid> monitorIds, DateTimeOffset since, int take,
        CancellationToken cancellationToken);
}

public sealed class PublicStatusService(IPublicStatusReader reader, TimeProvider time)
{
    private const int MaxIncidents = 20;

    public async Task<PublicStatusResponse?> GetAsync(string slug, CancellationToken cancellationToken)
    {
        var page = await reader.FindAsync(slug.ToLowerInvariant(), cancellationToken);
        return page is null ? null : await BuildAsync(page, cancellationToken);
    }

    /// <summary>The page shown at a customer's own domain.</summary>
    public async Task<PublicStatusResponse?> GetByDomainAsync(string domain, CancellationToken cancellationToken)
    {
        var page = await reader.FindByDomainAsync(CustomDomains.Normalize(domain), cancellationToken);
        return page is null ? null : await BuildAsync(page, cancellationToken);
    }

    /// <summary>Whether a domain is one we serve, which is what decides if it may get a certificate.</summary>
    public async Task<bool> ServesDomainAsync(string? domain, CancellationToken cancellationToken)
    {
        var name = CustomDomains.Normalize(domain);

        return CustomDomains.IsValid(name) && await reader.FindByDomainAsync(name, cancellationToken) is not null;
    }

    private async Task<PublicStatusResponse> BuildAsync(PublishedPage page, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var firstDay = today.AddDays(1 - StatusPageRules.HistoryDays);

        var monitors = await reader.MonitorsAsync(page, cancellationToken);
        Guid[] ids = [.. monitors.Select(m => m.MonitorId)];

        // Yesterday comes from raw results too: until the nightly rollup runs, it is only there.
        var days = await reader.DaysAsync(page, ids, firstDay, today.AddDays(-1), cancellationToken);
        var since = new DateTimeOffset(firstDay.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
        var incidents = await reader.IncidentsAsync(page, ids, since, MaxIncidents, cancellationToken);

        var daysByMonitor = days.ToLookup(d => d.MonitorId);
        var names = monitors.ToDictionary(m => m.MonitorId, m => m.Name);

        return new PublicStatusResponse(
            page.Title,
            page.LogoUrl,
            StatusPageRules.Overall(monitors.Select(m => m.Status)),
            now,
            firstDay,
            [.. monitors.Select(m => ToMonitor(m, [.. daysByMonitor[m.MonitorId]], firstDay))],
            [.. incidents.Select(i => new PublicIncident(
                names[i.MonitorId], i.StartedAt, i.ResolvedAt, i.DurationSec))]);
    }

    private static PublicMonitor ToMonitor(
        PublishedMonitor monitor, IReadOnlyList<MonitorDay> days, DateOnly firstDay)
    {
        var uptime = new decimal?[StatusPageRules.HistoryDays];
        foreach (var day in days)
        {
            var index = day.Date.DayNumber - firstDay.DayNumber;
            if (index >= 0 && index < uptime.Length)
            {
                uptime[index] = Uptime.Percent(day.Checks, day.Failures);
            }
        }

        return new PublicMonitor(
            monitor.Name,
            monitor.Status,
            Uptime.Percent(days.Sum(d => (long)d.Checks), days.Sum(d => (long)d.Failures)),
            uptime);
    }
}
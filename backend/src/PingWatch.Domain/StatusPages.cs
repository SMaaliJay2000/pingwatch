namespace PingWatch.Domain;

public class StatusPage : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Slug { get; set; }
    public required string Title { get; set; }
    public string? CustomDomain { get; set; }
    public string? LogoUrl { get; set; }
    public bool IsPublic { get; set; }
}

public class StatusPageMonitor : ITenantOwned
{
    public Guid AccountId { get; set; }
    public Guid StatusPageId { get; set; }
    public Guid MonitorId { get; set; }
    public string? DisplayName { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>What a status page's banner says.</summary>
public enum OverallStatus { Unknown, Operational, PartialOutage, MajorOutage }

public static class StatusPageRules
{
    /// <summary>The days of uptime a public page shows, today included.</summary>
    public const int HistoryDays = 90;

    /// <summary>Paused and not yet checked monitors say nothing either way.</summary>
    public static OverallStatus Overall(IEnumerable<MonitorStatus> monitors)
    {
        var known = monitors.Where(s => s is MonitorStatus.Up or MonitorStatus.Down).ToList();
        var down = known.Count(s => s == MonitorStatus.Down);

        if (known.Count == 0)
        {
            return OverallStatus.Unknown;
        }

        if (down == 0)
        {
            return OverallStatus.Operational;
        }

        return down == known.Count ? OverallStatus.MajorOutage : OverallStatus.PartialOutage;
    }
}
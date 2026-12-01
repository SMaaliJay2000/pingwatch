namespace PingWatch.Domain;

public enum BillingInterval { Monthly, Yearly }

/// <summary>A subscription as the billing provider described it at one moment.</summary>
/// <param name="Plan">The plan it pays for now. Free once it is paused or cancelled.</param>
/// <param name="EndsAt">Set when it is due to be cancelled at that time.</param>
public sealed record SubscriptionUpdate(
    string SubscriptionId,
    string CustomerId,
    SubscriptionStatus Status,
    PlanTier Plan,
    string? PriceId,
    DateTimeOffset OccurredAt,
    DateTimeOffset? EndsAt);

public enum SubscriptionOutcome
{
    Applied,

    /// <summary>Older than what the account already reflects.</summary>
    Stale,

    /// <summary>The account is still on a different subscription.</summary>
    OtherSubscription,
}

/// <summary>
/// A webhook event that has been handled. Its id is the provider's, so a second delivery
/// of the same event is recognised.
/// </summary>
public class BillingEvent
{
    public required string Id { get; set; }
    public required string Type { get; set; }
    public DateTimeOffset OccurredAt { get; set; }
    public DateTimeOffset ReceivedAt { get; set; }
}

public static class Downgrade
{
    /// <summary>
    /// The monitors to pause so that no more than the plan allows stay active:
    /// all but the oldest ones.
    /// </summary>
    public static IReadOnlyList<UptimeMonitor> MonitorsToPause(
        IEnumerable<UptimeMonitor> monitors, PlanLimits limits) =>
        [.. monitors
            .Where(m => m.Status != MonitorStatus.Paused)
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
            .Skip(limits.MaxMonitors)];
}
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>An open incident and one channel that wants reminders about it.</summary>
public sealed record ReminderCandidate(
    Guid AccountId,
    Guid MonitorId,
    Guid ChannelId,
    Guid IncidentId,
    DateTimeOffset IncidentStartedAt,
    DateTimeOffset? LastAlertAt);

/// <summary>The current state of everything a delivery refers to.</summary>
public sealed record DeliveryContext(
    AlertChannel Channel,
    UptimeMonitor Monitor,
    Incident? Incident,
    PlanTier Plan,
    bool IsLinked,
    string? TimeZone = null);

/// <summary>The alert queue. Used by the worker, so it works across all accounts.</summary>
public interface IAlertStore
{
    /// <summary>The channels the monitor alerts.</summary>
    Task<IReadOnlyList<Guid>> LinkedChannelsAsync(Guid monitorId, CancellationToken cancellationToken);

    /// <summary>
    /// Stores deliveries, skipping any whose key the channel already has. Joins the
    /// current transaction, if there is one. Returns how many were new.
    /// </summary>
    Task<int> EnqueueAsync(IReadOnlyCollection<AlertDelivery> deliveries, CancellationToken cancellationToken);

    /// <summary>
    /// Open incidents that started at or before <paramref name="startedBefore"/>, for monitors that
    /// aren't paused, with each linked channel that wants reminders.
    /// </summary>
    Task<IReadOnlyList<ReminderCandidate>> ReminderCandidatesAsync(
        DateTimeOffset startedBefore, CancellationToken cancellationToken);

    /// <summary>
    /// Takes due deliveries and leases them. No account gets more than
    /// <paramref name="perAccount"/> in flight, so one with many slow channels can't delay
    /// everyone. A delivery waits for earlier ones of the same incident and channel,
    /// so "recovered" never arrives before "down".
    /// </summary>
    Task<IReadOnlyList<AlertDelivery>> ClaimDueAsync(
        int limit, int perAccount, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>Null when the channel or monitor no longer exists.</summary>
    Task<DeliveryContext?> LoadContextAsync(AlertDelivery delivery, CancellationToken cancellationToken);

    Task CancelAsync(Guid deliveryId, CancellationToken cancellationToken);

    /// <summary>
    /// Writes the attempt to alert_log and updates the delivery, together. Does nothing if
    /// the delivery was deleted while it was being sent.
    /// </summary>
    Task RecordAttemptAsync(
        Guid deliveryId, DeliveryStatus status, int attempts, DateTimeOffset nextAttemptAt, AlertLogEntry log,
        CancellationToken cancellationToken);
}
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>Decides which alerts are owed and queues them.</summary>
public sealed class AlertPlanner(IAlertStore store, TimeProvider time)
{
    /// <summary>
    /// Call inside the transaction that made the change, so the alerts are
    /// stored if and only if the change is.
    /// </summary>
    public async Task HandleAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        Func<Guid, AlertDelivery> create;

        switch (domainEvent)
        {
            case MonitorWentDown down:
                create = channel => New(
                    down, channel, DeliveryKind.Down, AlertRules.DownKey(down.IncidentId), now, down.IncidentId);
                break;

            case MonitorRecovered up:
                create = channel => New(
                    up, channel, DeliveryKind.Up, AlertRules.UpKey(up.IncidentId), now, up.IncidentId);
                break;

            case SslExpiring ssl when AlertRules.SslThreshold(ssl.DaysLeft) is { } threshold:
                // Raised on every check in the window. The key lets each warning through once.
                var key = AlertRules.SslKey(ssl.MonitorId, ssl.ExpiresAt, threshold);
                create = channel =>
                {
                    var delivery = New(ssl, channel, DeliveryKind.SslWarning, key, now, null);
                    delivery.SslExpiresAt = ssl.ExpiresAt;
                    delivery.SslDaysLeft = ssl.DaysLeft;
                    return delivery;
                };
                break;

            default:
                return;
        }

        var channels = await store.LinkedChannelsAsync(domainEvent.MonitorId, cancellationToken);
        if (channels.Count > 0)
        {
            await store.EnqueueAsync([.. channels.Select(create)], cancellationToken);
        }
    }

    /// <summary>Queues the reminders that are due. Safe to call as often as you like.</summary>
    public async Task<int> QueueRemindersAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var candidates = await store.ReminderCandidatesAsync(
            now - AlertRules.ReminderInterval, cancellationToken);

        List<AlertDelivery> due =
        [
            .. candidates
                .Where(c => AlertRules.IsReminderDue(c.IncidentStartedAt, c.LastAlertAt, now))
                .Select(c => new AlertDelivery
                {
                    AccountId = c.AccountId,
                    MonitorId = c.MonitorId,
                    ChannelId = c.ChannelId,
                    IncidentId = c.IncidentId,
                    Kind = DeliveryKind.Reminder,
                    DedupeKey = AlertRules.ReminderKey(c.IncidentId, c.IncidentStartedAt, now),
                    NextAttemptAt = now,
                    CreatedAt = now,
                }),
        ];

        return due.Count == 0 ? 0 : await store.EnqueueAsync(due, cancellationToken);
    }

    private static AlertDelivery New(
        IDomainEvent source, Guid channelId, DeliveryKind kind, string key, DateTimeOffset now, Guid? incidentId) =>
        new()
        {
            AccountId = source.AccountId,
            MonitorId = source.MonitorId,
            ChannelId = channelId,
            IncidentId = incidentId,
            Kind = kind,
            DedupeKey = key,
            NextAttemptAt = now,
            CreatedAt = now,
        };
}
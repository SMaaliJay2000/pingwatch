using Microsoft.Extensions.Logging;
using PingWatch.Application.Auth;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>Makes one attempt to send one queued alert, and records the outcome.</summary>
public sealed class AlertDeliveryProcessor(
    IAlertStore store,
    IEnumerable<IAlertSender> senders,
    IChannelProtector protector,
    AuthLinkOptions links,
    TimeProvider time,
    ILogger<AlertDeliveryProcessor> logger)
{
    public async Task DeliverAsync(AlertDelivery delivery, CancellationToken cancellationToken)
    {
        var context = await store.LoadContextAsync(delivery, cancellationToken);
        if (context is null || !StillWanted(delivery, context))
        {
            await store.CancelAsync(delivery.Id, cancellationToken);
            return;
        }

        string? error = null;
        try
        {
            var sender = senders.Single(s => s.Type == context.Channel.Type);
            var config = protector.Unprotect(context.Channel.ConfigJson);

            await sender.SendAsync(config, Message(delivery, context), cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Shutting down. The lease expires and another attempt follows.
            throw;
        }
        catch (AlertSendException exception)
        {
            error = exception.Message;
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Alert delivery {DeliveryId} failed unexpectedly", delivery.Id);
            error = "The alert could not be sent.";
        }

        var now = time.GetUtcNow();
        var attempts = delivery.Attempts + 1;
        var retryIn = error is null ? null : AlertRules.RetryDelay(attempts);
        var status = error is null ? DeliveryStatus.Sent
            : retryIn is null ? DeliveryStatus.Failed
            : DeliveryStatus.Pending;

        await store.RecordAttemptAsync(
            delivery.Id,
            status,
            attempts,
            now + (retryIn ?? TimeSpan.Zero),
            new AlertLogEntry
            {
                AccountId = delivery.AccountId,
                MonitorId = delivery.MonitorId,
                IncidentId = delivery.IncidentId,
                ChannelId = delivery.ChannelId,
                Type = AlertRules.LogType(delivery.Kind),
                SentAt = now,
                Success = error is null,
                Error = error,
            },
            cancellationToken);
    }

    // Things may have changed since the alert was queued, or since its last attempt.
    private static bool StillWanted(AlertDelivery delivery, DeliveryContext context) =>
        context.IsLinked
        // SPEC section 6: a paused monitor sends no alerts.
        && context.Monitor.Status != MonitorStatus.Paused
        // Covers a downgrade.
        && Plans.For(context.Plan).AllowsChannel(context.Channel.Type)
        && (context.Channel.Type != AlertChannelType.Email || context.Channel.IsVerified)
        && (delivery.Kind != DeliveryKind.Reminder
            || (context.Channel.SendReminders && context.Incident is { ResolvedAt: null }));

    private AlertMessage Message(AlertDelivery delivery, DeliveryContext context)
    {
        var monitor = context.Monitor;

        return new AlertMessage(
            delivery.Kind switch
            {
                DeliveryKind.Down => AlertEvent.Down,
                DeliveryKind.Reminder => AlertEvent.StillDown,
                DeliveryKind.Up => AlertEvent.Recovered,
                DeliveryKind.SslWarning => AlertEvent.SslExpiring,
                _ => throw new ArgumentOutOfRangeException(nameof(delivery), delivery.Kind, null),
            },
            new AlertMonitor(monitor.Id, monitor.Name, monitor.Url ?? $"{monitor.Host}:{monitor.Port}"),
            time.GetUtcNow(),
            $"{links.AppBaseUrl.TrimEnd('/')}/app/monitors/{monitor.Id}",
            context.Incident is { } incident
                ? new AlertIncident(
                    incident.Id, incident.StartedAt, incident.Cause, incident.ResolvedAt, incident.DurationSec)
                : null,
            delivery.SslExpiresAt is { } expiresAt
                ? new AlertCertificate(expiresAt, delivery.SslDaysLeft!.Value)
                : null,
            context.TimeZone);
    }
}
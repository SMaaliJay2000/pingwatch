using PingWatch.Domain;
using PingWatch.Application.Alerts;

namespace PingWatch.Application.Checks;

public sealed class CheckResultProcessor(
    ICheckStore store, AlertPlanner alerts, IDomainEventPublisher publisher, TimeProvider time)
{
    public Task<CheckTransition> ProcessAsync(
        CheckJob job, CheckRunResult result, CancellationToken cancellationToken) =>
        RecordAsync(
            job.MonitorId,
            // Edited while the check was running, or, for a heartbeat, the ping came after all
            // or the job was given more time.
            (monitor, now) => !job.IsStaleFor(monitor)
                && (monitor.Type != MonitorType.Heartbeat || monitor.IsPingOverdue(now)),
            result,
            cancellationToken);

    /// <summary>Records a call from a heartbeat monitor's job. False if no monitor has the token.</summary>
    public async Task<bool> PingAsync(string token, CancellationToken cancellationToken)
    {
        if (await store.FindHeartbeatIdAsync(token, cancellationToken) is not { } monitorId)
        {
            return false;
        }

        await RecordAsync(
            monitorId,
            // The address may have been replaced since the lookup.
            (monitor, _) => monitor.HeartbeatToken == token,
            new CheckRunResult(IsUp: true),
            cancellationToken);

        return true;
    }

    private async Task<CheckTransition> RecordAsync(
        Guid monitorId,
        Func<UptimeMonitor, DateTimeOffset, bool> stillApplies,
        CheckRunResult result,
        CancellationToken cancellationToken)
    {
        var events = new List<IDomainEvent>();

        var transition = await store.WithMonitorLockAsync(
            monitorId,
            async monitor =>
            {
                var now = time.GetUtcNow();

                // Deleted or paused in the meantime.
                if (monitor is null || monitor.Status == MonitorStatus.Paused || !stillApplies(monitor, now))
                {
                    return CheckTransition.Ignored;
                }

                var openIncident = await store.FindOpenIncidentAsync(monitor.Id, cancellationToken);
                var change = monitor.RecordCheck(result.IsUp, now);

                // A late ping is looked at twice before it counts, but it is one failure.
                if (monitor.Type != MonitorType.Heartbeat || change != CheckTransition.RetryScheduled)
                {
                    store.Add(new CheckResult
                    {
                        AccountId = monitor.AccountId,
                        MonitorId = monitor.Id,
                        CheckedAt = now,
                        IsUp = result.IsUp,
                        StatusCode = result.StatusCode,
                        ResponseMs = result.ResponseMs,
                        Error = result.Error,
                    });
                }

                if (result.IsUp && openIncident is not null)
                {
                    // Also closes an incident left over from a race, without announcing a recovery.
                    openIncident.Resolve(now);

                    if (change == CheckTransition.Recovered)
                    {
                        events.Add(new MonitorRecovered(
                            monitor.AccountId, monitor.Id, openIncident.Id, now, openIncident.DurationSec!.Value));
                    }
                }
                else if (change == CheckTransition.WentDown && openIncident is null)
                {
                    var incident = new Incident
                    {
                        AccountId = monitor.AccountId,
                        MonitorId = monitor.Id,
                        StartedAt = now,
                        Cause = result.Error ?? "Check failed",
                    };
                    store.Add(incident);
                    events.Add(new MonitorWentDown(
                        monitor.AccountId, monitor.Id, incident.Id, now, incident.Cause));
                }

                if (monitor.Type == MonitorType.Ssl && result.CertificateExpiresAt is { } expiresAt)
                {
                    var daysLeft = SslExpiry.DaysLeft(expiresAt, now);
                    if (SslExpiry.NeedsWarning(daysLeft))
                    {
                        events.Add(new SslExpiring(monitor.AccountId, monitor.Id, expiresAt, daysLeft));
                    }
                }

                await store.SaveAsync(cancellationToken);

                
                // In this transaction, so a crash can't keep an incident and lose its alert.
                // After the save, because queued alerts refer to the incident's row.
                foreach (var domainEvent in events)
                {
                    await alerts.HandleAsync(domainEvent, cancellationToken);
                }

                return change;
            },
            cancellationToken);

        // Only after the commit, so nobody is told about a change that was rolled back.
        foreach (var domainEvent in events)
        {
            await publisher.PublishAsync(domainEvent, cancellationToken);
        }

        return transition;
    }
}
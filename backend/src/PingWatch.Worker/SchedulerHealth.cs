using Microsoft.Extensions.Diagnostics.HealthChecks;
using PingWatch.Application.Email;

namespace PingWatch.Worker;

/// <summary>Remembers when the scheduler last completed a cycle.</summary>
public sealed class SchedulerHealth(TimeProvider time)
{
    public static readonly TimeSpan StallThreshold = TimeSpan.FromSeconds(60);

    private readonly long _startedAt = time.GetUtcNow().UtcTicks;
    private long _lastCycleAt;
    private long _lastReportAt;
    private int _alerted;

    public void RecordCycle() => Interlocked.Exchange(ref _lastCycleAt, time.GetUtcNow().UtcTicks);

    public TimeSpan SinceLastCycle
    {
        get
        {
            var last = Interlocked.Read(ref _lastCycleAt);
            return TimeSpan.FromTicks(time.GetUtcNow().UtcTicks - (last == 0 ? _startedAt : last));
        }
    }

    public bool IsReady => Interlocked.Read(ref _lastCycleAt) != 0 && SinceLastCycle <= StallThreshold;

    /// <summary>
    /// True once for each stall, when someone should be told. It asks again after
    /// <see cref="AlertNotDelivered"/>.
    /// </summary>
    public bool TryClaimAlert()
    {
        if (SinceLastCycle <= StallThreshold)
        {
            Interlocked.Exchange(ref _alerted, 0);
            return false;
        }

        return Interlocked.Exchange(ref _alerted, 1) == 0;
    }

    public void AlertNotDelivered() => Interlocked.Exchange(ref _alerted, 0);

    /// <summary>True when a stall should be logged: once it passes 60 s, then once a minute.</summary>
    public bool ShouldReportStall()
    {
        if (SinceLastCycle <= StallThreshold)
        {
            _lastReportAt = 0;
            return false;
        }

        var now = time.GetUtcNow().UtcTicks;
        if (_lastReportAt != 0 && now - _lastReportAt < StallThreshold.Ticks)
        {
            return false;
        }

        _lastReportAt = now;
        return true;
    }
}

public sealed class SchedulerHealthCheck(SchedulerHealth health) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(health.IsReady
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("The scheduler has not completed a cycle recently."));
}

public sealed record MonitoringOptions(string? AlertEmail);

// Separate from the scheduler, so a hung scheduler can't silence its own alarm. It can't
// report a worker that has stopped altogether: an outside monitor has to watch for that.
public sealed class SchedulerWatchdog(
    SchedulerHealth health, MonitoringOptions monitoring, IEmailSender email, TimeProvider time,
    ILogger<SchedulerWatchdog> logger) : BackgroundService
{
    /// <summary>One look at the scheduler: log a stall, and email about a new one.</summary>
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        if (health.ShouldReportStall())
        {
            logger.LogCritical(
                "Heartbeat missed: the scheduler has not completed a cycle for {Seconds} s",
                (int)health.SinceLastCycle.TotalSeconds);
        }

        if (string.IsNullOrWhiteSpace(monitoring.AlertEmail) || !health.TryClaimAlert())
        {
            return;
        }

        try
        {
            await email.SendAsync(
                new EmailMessage(
                    monitoring.AlertEmail,
                    "PingWatch has stopped checking monitors",
                    "The check scheduler has not completed a cycle for "
                    + $"{(int)health.SinceLastCycle.TotalSeconds} seconds. Monitors are not being checked. "
                    + "Look at the worker's logs."),
                cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            health.AlertNotDelivered();
            logger.LogError(exception, "Could not email the scheduler alert");
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10), time);

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await CheckAsync(stoppingToken);
        }
    }
}
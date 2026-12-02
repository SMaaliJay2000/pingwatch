using FluentValidation;
using FluentValidation.Results;
using PingWatch.Application.Accounts;
using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.Application.Monitors;

public sealed class MonitorService(
    IMonitorStore monitors,
    IMonitorHistory history,
    IAccountReader accounts,
    ChannelService channels,
    ITenantContext tenant)
{
    // Enough for the dashboard's sparkline.
    private const int RecentChecks = 30;

    public async Task<IReadOnlyList<MonitorResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await monitors.ListAsync(cancellationToken);
        Guid[] ids = [.. all.Select(m => m.Id)];
        var totals = await Last24HoursAsync(ids, cancellationToken);
        var links = await monitors.ChannelIdsAsync(ids, cancellationToken);

        var recent = await history.RecentResponsesAsync(ids, RecentChecks, cancellationToken);

        return
        [
            .. all.Select(m => ToResponse(
                m, totals.GetValueOrDefault(m.Id), [.. links[m.Id]], [.. recent[m.Id]])),
        ];
    }

    public async Task<MonitorResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var monitor = await monitors.FindAsync(id, cancellationToken);
        return monitor is null ? null : await ToResponseAsync(monitor, cancellationToken);
    }

    public async Task<MonitorResponse> CreateAsync(MonitorRequest request, CancellationToken cancellationToken)
    {
        var limits = await GetLimitsAsync(cancellationToken);
        await new MonitorValidator(limits).ValidateAndThrowAsync(request, cancellationToken);

        var accountId = tenant.AccountId ?? throw new InvalidOperationException("There is no current account.");

        return await monitors.WithAccountLockAsync(
            async () =>
            {
                // Read again under the lock: a downgrade takes it too.
                var current = await GetLimitsAsync(cancellationToken);

                // Paused monitors count too.
                if (!current.CanAddMonitor(await monitors.CountAsync(cancellationToken)))
                {
                    throw new PlanLimitException($"Your plan allows {current.MaxMonitors} monitors.");
                }

                var channelIds = request.ChannelIds is null
                    ? await channels.DefaultChannelIdsAsync(cancellationToken)
                    : await channels.RequireOwnAsync(request.ChannelIds, cancellationToken);

                var monitor = new UptimeMonitor { AccountId = accountId, Name = "" };
                Apply(monitor, request);
                // A job that runs at set times is waited for from the first slot, with no ping yet.
                if (monitor.RunsAtSetTimes)
                {
                    monitor.ExpectPingAfter(DateTimeOffset.UtcNow);
                }

                monitors.Add(monitor);
                await monitors.SetChannelsAsync(monitor, channelIds, cancellationToken);
                await monitors.SaveAsync(cancellationToken);

                return ToResponse(monitor, null, channelIds, []);
            },
            cancellationToken);
    }

    public async Task<MonitorResponse?> UpdateAsync(
        Guid id, MonitorRequest request, CancellationToken cancellationToken)
    {
        var limits = await GetLimitsAsync(cancellationToken);
        await new MonitorValidator(limits).ValidateAndThrowAsync(request, cancellationToken);

        var monitor = await monitors.FindAsync(id, cancellationToken);
        if (monitor is null)
        {
            return null;
        }

        // One is called by the job and the others call out, so their history and settings
        // have nothing in common.
        if ((monitor.Type == MonitorType.Heartbeat) != (request.Type == MonitorType.Heartbeat))
        {
            throw new ValidationException(
            [
                new ValidationFailure(
                    nameof(MonitorRequest.Type),
                    "A monitor can't be changed to or from a heartbeat. Create a new one instead."),
            ]);
        }

        if (request.ChannelIds is not null)
        {
            var channelIds = await channels.RequireOwnAsync(request.ChannelIds, cancellationToken);
            await monitors.SetChannelsAsync(monitor, channelIds, cancellationToken);
        }

        var oldTarget = (monitor.Type, monitor.Url, monitor.Host, monitor.Port);
        var oldSchedule = monitor.ScheduleKey();
        Apply(monitor, request);

        if (monitor.Type == MonitorType.Heartbeat)
        {
            // The deadline moves only with the schedule: a rename must not take time from the job,
            // or give it more.
            if (monitor.Status != MonitorStatus.Paused && oldSchedule != monitor.ScheduleKey())
            {
                monitor.ExpectPingAfter(DateTimeOffset.UtcNow);
                monitor.ConsecutiveFailures = 0;
            }
        }

        else if (monitor.Status != MonitorStatus.Paused)
        {
            // A new target is checked right away; otherwise a shorter interval just pulls the next check in.
            var now = DateTimeOffset.UtcNow;
            var latest = now.AddSeconds(monitor.IntervalSec);

            if (oldTarget != (monitor.Type, monitor.Url, monitor.Host, monitor.Port))
            {
                monitor.NextCheckAt = now;
                
                // A failure of the old target must not count against the new one.
                monitor.ConsecutiveFailures = 0;
            }
            else if (monitor.NextCheckAt > latest)
            {
                monitor.NextCheckAt = latest;
            }
        }

        await monitors.SaveAsync(cancellationToken);
        return await ToResponseAsync(monitor, cancellationToken);
    }

    /// <summary>
    /// Gives a heartbeat monitor a new address; the old one stops working at once.
    /// Null if there is no such heartbeat monitor.
    /// </summary>
    public async Task<MonitorResponse?> ReplaceHeartbeatTokenAsync(Guid id, CancellationToken cancellationToken)
    {
        var monitor = await monitors.FindAsync(id, cancellationToken);
        if (monitor is not { Type: MonitorType.Heartbeat })
        {
            return null;
        }

        monitor.HeartbeatToken = HeartbeatRules.NewToken();
        await monitors.SaveAsync(cancellationToken);

        return await ToResponseAsync(monitor, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        monitors.DeleteAsync(id, cancellationToken);

    public async Task<MonitorResponse?> PauseAsync(Guid id, CancellationToken cancellationToken)
    {
        var monitor = await monitors.FindAsync(id, cancellationToken);
        if (monitor is null)
        {
            return null;
        }

        if (monitor.Pause())
        {
            // Downtime can't be measured while paused, and a later first check would never close it.
            var incident = await monitors.FindOpenIncidentAsync(id, cancellationToken);
            incident?.Resolve(DateTimeOffset.UtcNow);
            await monitors.SaveAsync(cancellationToken);
        }

        return await ToResponseAsync(monitor, cancellationToken);
    }

    public async Task<MonitorResponse?> ResumeAsync(Guid id, CancellationToken cancellationToken)
    {
        var monitor = await monitors.WithAccountLockAsync(
            async () =>
            {
                // Read under the lock: a downgrade takes it too.
                var limits = await GetLimitsAsync(cancellationToken);

                var found = await monitors.FindAsync(id, cancellationToken);
                if (found is null || found.Status != MonitorStatus.Paused)
                {
                    return found;
                }

                // After a downgrade, resuming must not get around the new plan's limits.
                if (!limits.CanAddMonitor(await monitors.CountActiveAsync(cancellationToken)))
                {
                    throw new PlanLimitException($"Your plan allows {limits.MaxMonitors} active monitors.");
                }

                if (!limits.AllowsInterval(found.IntervalSec))
                {
                    throw new PlanLimitException(
                        $"Your plan allows one check every {limits.MinIntervalSec} seconds at the most. "
                        + "Change the interval first.");
                }

                found.Resume(DateTimeOffset.UtcNow);
                await monitors.SaveAsync(cancellationToken);
                return found;
            },
            cancellationToken);

        return monitor is null ? null : await ToResponseAsync(monitor, cancellationToken);
    }

    private async Task<PlanLimits> GetLimitsAsync(CancellationToken cancellationToken)
    {
        var account = await accounts.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("There is no current account.");

        return Plans.For(account.Plan);
    }

    private async Task<IReadOnlyDictionary<Guid, CheckTotals>> Last24HoursAsync(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0
            ? new Dictionary<Guid, CheckTotals>()
            : await history.TotalsSinceAsync(ids, DateTimeOffset.UtcNow.AddHours(-24), cancellationToken);

    private async Task<MonitorResponse> ToResponseAsync(UptimeMonitor monitor, CancellationToken cancellationToken)
    {
        var totals = await Last24HoursAsync([monitor.Id], cancellationToken);
        var links = await monitors.ChannelIdsAsync([monitor.Id], cancellationToken);

        var recent = await history.RecentResponsesAsync([monitor.Id], RecentChecks, cancellationToken);

        return ToResponse(
            monitor, totals.GetValueOrDefault(monitor.Id), [.. links[monitor.Id]], [.. recent[monitor.Id]]);
    }

    private static MonitorResponse ToResponse(
        UptimeMonitor m, CheckTotals? last24Hours, IReadOnlyList<Guid> channelIds,
        IReadOnlyList<int?> recentResponseMs) => new(
        m.Id, m.Name, m.Type, m.Url, m.Host, m.Port, m.Method, m.ExpectedStatus, m.Keyword, m.KeywordMode,
        m.TimeoutMs, m.IntervalSec, m.Status, m.LastCheckedAt, m.CreatedAt,
        last24Hours is null ? null : Uptime.Percent(last24Hours.Checks, last24Hours.Failures),
        channelIds, recentResponseMs, m.GraceSec, m.LastPingAt, m.HeartbeatToken,
        m.ScheduleMinutes?.Select(HeartbeatSchedule.FormatTime).ToList(), m.ScheduleDays, m.ScheduleTimeZone,
        m.Type == MonitorType.Heartbeat ? m.PingDeadline : null);

    private static int ParseTime(string time) =>
        HeartbeatSchedule.TryParseTime(time, out var minutes) ? minutes : throw new ArgumentException(time);

    // The request is already validated. Fields that don't belong to the type are cleared.
    private static void Apply(UptimeMonitor monitor, MonitorRequest request)
    {
        var type = request.Type!.Value;
        var usesUrl = type is MonitorType.Http or MonitorType.Keyword;
        var isHeartbeat = type == MonitorType.Heartbeat;

        monitor.Name = request.Name!.Trim();
        monitor.Type = type;
        monitor.Url = usesUrl ? request.Url!.Trim() : null;
        monitor.Host = usesUrl || isHeartbeat ? null : request.Host;
        monitor.Port = type switch
        {
            MonitorType.Tcp => request.Port,
            MonitorType.Ssl => request.Port ?? 443,
            _ => null,
        };
        monitor.Method = usesUrl ? request.Method ?? CheckMethod.Get : null;
        monitor.ExpectedStatus = (usesUrl ? request.ExpectedStatus?.Trim() : null) ?? "200-399";
        monitor.Keyword = type == MonitorType.Keyword ? request.Keyword : null;
        monitor.KeywordMode = type == MonitorType.Keyword ? request.KeywordMode ?? KeywordMode.Contains : null;
        monitor.TimeoutMs = request.TimeoutMs ?? (type == MonitorType.Tcp ? 5_000 : 10_000);
        // Certificates are checked daily by default.
        monitor.IntervalSec = request.IntervalSec ?? type switch
        {
            MonitorType.Ssl => MonitorRules.MaxIntervalSec,
            MonitorType.Heartbeat => HeartbeatRules.DefaultPeriodSec,
            _ => 300,
        };

        // At set times, the interval isn't used for timing: it only spaces the repeats while a job stays late.
        var atSetTimes = isHeartbeat && request.ScheduleTimes is not null;
        monitor.ScheduleTimeZone = atSetTimes ? request.ScheduleTimeZone : null;
        monitor.ScheduleDays = atSetTimes ? [.. (request.ScheduleDays ?? HeartbeatSchedule.EveryDay).Order()] : null;
        monitor.ScheduleMinutes = atSetTimes ? [.. request.ScheduleTimes!.Select(ParseTime).Order()] : null;
        if (!atSetTimes)
        {
            monitor.ExpectingSince = null;
        }
        monitor.GraceSec = isHeartbeat ? request.GraceSec ?? HeartbeatRules.DefaultGraceSec : null;
        // Kept through edits: the user's job already has it.
        monitor.HeartbeatToken = isHeartbeat ? monitor.HeartbeatToken ?? HeartbeatRules.NewToken() : null;
    }
}
namespace PingWatch.Domain;

public class UptimeMonitor : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public required string Name { get; set; }
    public MonitorType Type { get; set; }
    public string? Url { get; set; }
    public string? Host { get; set; }
    public int? Port { get; set; }
    public CheckMethod? Method { get; set; }
    public string ExpectedStatus { get; set; } = "200-399";
    public string? Keyword { get; set; }
    public KeywordMode? KeywordMode { get; set; }
    public int TimeoutMs { get; set; } = 10_000;
    public int IntervalSec { get; set; } = 300;
    public MonitorStatus Status { get; set; } = MonitorStatus.Pending;
    public DateTimeOffset? LastCheckedAt { get; set; }
    public DateTimeOffset NextCheckAt { get; set; } = DateTimeOffset.UtcNow;
    public int ConsecutiveFailures { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    // These belong to heartbeat monitors. IntervalSec is how often the job runs, unless it runs at
    // set times (the schedule fields below), when IntervalSec is not used for timing.

    /// <summary>The secret part of the address the job calls.</summary>
    public string? HeartbeatToken { get; set; }

    /// <summary>How late a ping may be before it counts as missed.</summary>
    public int? GraceSec { get; set; }

    public DateTimeOffset? LastPingAt { get; set; }

    /// <summary>The time zone of the set times, as an IANA id. Null for a job that runs every so often.</summary>
    public string? ScheduleTimeZone { get; set; }

    /// <summary>The days the job runs, as <see cref="DayOfWeek"/> numbers.</summary>
    public int[]? ScheduleDays { get; set; }

    /// <summary>The times of day the job runs, as minutes after midnight.</summary>
    public int[]? ScheduleMinutes { get; set; }

    /// <summary>Where the wait for the next ping is counted from: the last ping, or when watching began.</summary>
    public DateTimeOffset? ExpectingSince { get; set; }

    public bool RunsAtSetTimes => ScheduleMinutes is { Length: > 0 };

    /// <summary>
    /// When the next ping is late. A job that runs every so often is not waited for until its first
    /// ping; one that runs at set times is, from the first slot after it was set up.
    /// </summary>
    public DateTimeOffset? PingDeadline => RunsAtSetTimes
        ? DeadlineAfter(ExpectingSince ?? CreatedAt)
        : LastPingAt is { } last ? DeadlineAfter(last) : null;

    public bool IsPingOverdue(DateTimeOffset now) => PingDeadline <= now;

    /// <summary>Gives the job its next period or slot, and its grace, counted from the given time.</summary>
    public void ExpectPingAfter(DateTimeOffset from)
    {
        if (RunsAtSetTimes)
        {
            ExpectingSince = from;
        }

        NextCheckAt = DeadlineAfter(from);
    }

    /// <summary>Changes to any of this restart the wait.</summary>
    public string ScheduleKey() =>
        string.Join('|', IntervalSec, GraceSec, ScheduleTimeZone, string.Join(',', ScheduleDays ?? []),
            string.Join(',', ScheduleMinutes ?? []));

    private DateTimeOffset DeadlineAfter(DateTimeOffset from)
    {
        var grace = TimeSpan.FromSeconds(GraceSec ?? 0);

        if (!RunsAtSetTimes)
        {
            return from.AddSeconds(IntervalSec) + grace;
        }

        // The zone was valid when saved. UTC is only a fallback for a system that has since lost it.
        var zone = TimeZones.Find(ScheduleTimeZone) ?? TimeZoneInfo.Utc;
        var slot = HeartbeatSchedule.NextSlotAfter(
            from.AddSeconds(HeartbeatSchedule.EarlySec), zone, ScheduleDays ?? HeartbeatSchedule.EveryDay,
            ScheduleMinutes!);

        return slot + grace;
    }


    /// <summary>Applies one check result, following the incident lifecycle in SPEC section 6.</summary>
    public CheckTransition RecordCheck(bool isUp, DateTimeOffset now)
    {
        if (Status == MonitorStatus.Paused)
        {
            return CheckTransition.Ignored;
        }

        LastCheckedAt = now;

        if (isUp)
        {
            var wasDown = Status == MonitorStatus.Down;
            Status = MonitorStatus.Up;
            ConsecutiveFailures = 0;

            // Only a ping from the job makes a heartbeat succeed.
            if (Type == MonitorType.Heartbeat)
            {
                LastPingAt = now;
                ExpectPingAfter(now);
            }

            return wasDown ? CheckTransition.Recovered : CheckTransition.NoChange;
        }

        ConsecutiveFailures++;

        if (Status == MonitorStatus.Down)
        {
            return CheckTransition.NoChange;
        }

        if (ConsecutiveFailures < CheckRules.FailuresToGoDown)
        {
            // Still up (or pending) until a quick retry confirms the failure.
            NextCheckAt = now + CheckRules.RetryDelay;
            return CheckTransition.RetryScheduled;
        }

        Status = MonitorStatus.Down;
        return CheckTransition.WentDown;
    }

    /// <summary>Stops scheduling. Returns false if it was already paused.</summary>
    public bool Pause()
    {
        if (Status == MonitorStatus.Paused)
        {
            return false;
        }

        Status = MonitorStatus.Paused;
        ConsecutiveFailures = 0;
        return true;
    }

    /// <summary>
    /// Returns to pending. A check is due now; a heartbeat's job gets a full period to call.
    /// Returns false if it wasn't paused.
    /// </summary>
    public bool Resume(DateTimeOffset now)
    {
        if (Status != MonitorStatus.Paused)
        {
            return false;
        }

        Status = MonitorStatus.Pending;
        ConsecutiveFailures = 0;

        if (Type == MonitorType.Heartbeat)
        {
            ExpectPingAfter(now);
        }
        else
        {
            NextCheckAt = now;
        }
        
        return true;
    }
}

public class CheckResult : ITenantOwned
{
    public long Id { get; set; }
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public DateTimeOffset CheckedAt { get; set; }
    public bool IsUp { get; set; }
    public int? StatusCode { get; set; }
    public int? ResponseMs { get; set; }
    public string? Error { get; set; }
    public string Region { get; set; } = "default";
}

public class DailyStat : ITenantOwned
{
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public DateOnly Date { get; set; }
    public int Checks { get; set; }
    public int Failures { get; set; }
    public decimal UptimePct { get; set; }
    public int? AvgMs { get; set; }
    public int? P95Ms { get; set; }
}

public class Incident : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public required string Cause { get; set; }
    public int? DurationSec { get; set; }

    /// <summary>Closes the incident and records how long it lasted. Does nothing if already closed.</summary>
    public void Resolve(DateTimeOffset now)
    {
        if (ResolvedAt is not null)
        {
            return;
        }

        ResolvedAt = now;
        DurationSec = (int)Math.Max(0, (now - StartedAt).TotalSeconds);
    }
}

namespace PingWatch.Domain;

public class AlertChannel : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public AlertChannelType Type { get; set; }

    /// <summary>Data Protection ciphertext, so it is text rather than jsonb.</summary>
    public required string ConfigJson { get; set; }

    /// <summary>
    /// An email channel gets alerts only once its address has agreed. For other types
    /// this only records that a test alert got through.
    /// </summary>
    public bool IsVerified { get; set; }
    
    /// <summary>
    /// Whether alerts may be sent at all. An email address must have agreed, and a Telegram
    /// chat must have been linked.
    /// </summary>
    public bool CanDeliver => Type is not (AlertChannelType.Email or AlertChannelType.Telegram) || IsVerified;

    /// <summary>Whether to repeat the alert every hour while a monitor stays down.</summary>
    public bool SendReminders { get; set; } = true;
}

public class MonitorChannel : ITenantOwned
{
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public Guid ChannelId { get; set; }
}

public class AlertLogEntry : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public Guid? IncidentId { get; set; }
    public Guid ChannelId { get; set; }
    public AlertType Type { get; set; }
    public DateTimeOffset SentAt { get; set; }
    public bool Success { get; set; }
    public string? Error { get; set; }
}

public enum DeliveryKind { Down, Up, Reminder, SslWarning }

public enum DeliveryStatus { Pending, Sent, Failed, Cancelled }

/// <summary>
/// One alert waiting to go to one channel. It is stored with the change that caused it,
/// so a restart can't lose it. Every attempt to send it is written to alert_log.
/// </summary>
public class AlertDelivery : ITenantOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AccountId { get; set; }
    public Guid MonitorId { get; set; }
    public Guid? IncidentId { get; set; }
    public Guid ChannelId { get; set; }
    public DeliveryKind Kind { get; set; }

    /// <summary>A channel gets each key once, which is what stops repeated alerts.</summary>
    public required string DedupeKey { get; set; }

    public DateTimeOffset? SslExpiresAt { get; set; }
    public int? SslDaysLeft { get; set; }

    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }

    /// <summary>Set while a worker is sending it, so no other one picks it up.</summary>
    public DateTimeOffset? LeasedUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Alerting rules from SPEC section 7.</summary>
public static class AlertRules
{
    public static readonly TimeSpan ReminderInterval = TimeSpan.FromMinutes(60);

    private static readonly TimeSpan[] RetryDelays =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(10)];

    // Ascending, so the first match is the closest threshold.
    private static readonly int[] SslWarningDays = [1, 7, 14, 30];

    /// <summary>How long to wait after this many failed attempts, or null to give up.</summary>
    public static TimeSpan? RetryDelay(int failedAttempts) =>
        failedAttempts <= RetryDelays.Length ? RetryDelays[failedAttempts - 1] : null;

    /// <summary>
    /// The warning that applies with this many days left, or null when none does. A certificate
    /// first seen with 5 days left gets the 7-day warning only, not the earlier ones too.
    /// </summary>
    public static int? SslThreshold(int daysLeft)
    {
        if (daysLeft < 0)
        {
            return null;
        }

        foreach (var threshold in SslWarningDays)
        {
            if (daysLeft <= threshold)
            {
                return threshold;
            }
        }

        return null;
    }

    /// <param name="lastAlertAt">When the latest down alert or reminder was queued for the channel.</param>
    public static bool IsReminderDue(
        DateTimeOffset incidentStartedAt, DateTimeOffset? lastAlertAt, DateTimeOffset now) =>
        now - incidentStartedAt >= ReminderInterval
        && now - (lastAlertAt ?? incidentStartedAt) >= ReminderInterval;

    /// <summary>alert_log has the three types in SPEC; a reminder is a repeated down alert.</summary>
    public static AlertType LogType(DeliveryKind kind) => kind switch
    {
        DeliveryKind.Down or DeliveryKind.Reminder => AlertType.Down,
        DeliveryKind.Up => AlertType.Up,
        DeliveryKind.SslWarning => AlertType.SslWarning,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string DownKey(Guid incidentId) => $"down:{incidentId:N}";

    public static string UpKey(Guid incidentId) => $"up:{incidentId:N}";

    public static string ReminderKey(Guid incidentId, DateTimeOffset startedAt, DateTimeOffset now) =>
        $"reminder:{incidentId:N}:{(long)((now - startedAt) / ReminderInterval)}";

    // The expiry date is part of the key, so a renewed certificate is warned about afresh.
    public static string SslKey(Guid monitorId, DateTimeOffset expiresAt, int threshold) =>
        $"ssl:{monitorId:N}:{expiresAt.ToUnixTimeSeconds()}:{threshold}";
}
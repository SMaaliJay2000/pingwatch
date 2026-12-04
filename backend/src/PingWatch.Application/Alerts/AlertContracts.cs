using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>What alert_channels.config_json holds, before encryption. Each type uses some of it.</summary>
public sealed record ChannelConfig(
    string? Email = null,
    string? Url = null,
    string? Secret = null,
    // Telegram: the chat alerts go to, and the one-time code that links it. The code is cleared once used.
    long? ChatId = null,
    string? ChatName = null,
    string? LinkSecret = null,
    DateTimeOffset? LinkExpiresAt = null);

public enum AlertEvent { Down, StillDown, Recovered, SslExpiring, Test }

public sealed record AlertMonitor(Guid Id, string Name, string Target);

public sealed record AlertIncident(
    Guid Id, DateTimeOffset StartedAt, string Cause, DateTimeOffset? ResolvedAt = null, int? DurationSec = null);

public sealed record AlertCertificate(DateTimeOffset ExpiresAt, int DaysLeft);

/// <summary>Everything a sender needs. <paramref name="Link"/> opens the monitor in the web app.</summary>
public sealed record AlertMessage(
    AlertEvent Event,
    AlertMonitor Monitor,
    DateTimeOffset SentAt,
    string Link,
    AlertIncident? Incident = null,
    AlertCertificate? Certificate = null,
    // The account's choice for times written in words. Webhook payloads stay in UTC.
    string? TimeZone = null);

public interface IAlertSender
{
    AlertChannelType Type { get; }

    /// <exception cref="AlertSendException">The alert did not get through.</exception>
    Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken);
}

/// <summary>The message is shown to users and stored in alert_log, so it must not hold secrets.</summary>
public sealed class AlertSendException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Stops confirmation emails being used to flood an inbox.</summary>
public interface IConfirmationThrottle
{
    /// <summary>Counts one email. False when the account or the address has had too many.</summary>
    bool TryAcquire(Guid accountId, string email);
}

/// <summary>Encrypts channel settings and signs email confirmation links.</summary>
public interface IChannelProtector
{
    string Protect(ChannelConfig config);

    ChannelConfig Unprotect(string protectedConfig);

    string CreateVerificationToken(Guid channelId, string email);

    /// <summary>Null when the token was changed, has expired or was never ours.</summary>
    (Guid ChannelId, string Email)? ReadVerificationToken(string token);
}
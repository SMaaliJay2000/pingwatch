using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>The words of an alert, shared by email, Slack and Discord.</summary>
public static class AlertText
{
    public static string Title(AlertMessage message)
    {
        var name = OneLine(message.Monitor.Name);

        return message.Event switch
        {
            AlertEvent.Down => $"DOWN: {name}",
            AlertEvent.StillDown => $"Still down: {name}",
            AlertEvent.Recovered => $"Recovered: {name}",
            AlertEvent.SslExpiring => message.Certificate!.DaysLeft == 0
                ? $"SSL certificate expires within a day: {name}"
                : $"SSL certificate expires in {Count(message.Certificate.DaysLeft, "day")}: {name}",
            AlertEvent.Test => "Test alert: this channel works",
            _ => throw new ArgumentOutOfRangeException(nameof(message), message.Event, null),
        };
    }

    public static string Details(AlertMessage message)
    {
        var lines = new List<string> { $"Target: {OneLine(message.Monitor.Target)}" };

        var zone = TimeZones.Find(message.TimeZone);

        if (message.Incident is { } incident)
        {
            lines.Add($"Cause: {OneLine(incident.Cause)}");
            lines.Add($"Started: {When(incident.StartedAt, zone)}");

            if (message.Event == AlertEvent.StillDown)
            {
                lines.Add($"Down for: {Duration((int)(message.SentAt - incident.StartedAt).TotalSeconds)}");
            }
            else if (message.Event == AlertEvent.Recovered && incident.DurationSec is { } seconds)
            {
                lines.Add($"Was down for: {Duration(seconds)}");
            }
        }

        if (message.Certificate is { } certificate)
        {
            lines.Add($"Expires: {When(certificate.ExpiresAt, zone)}");
        }

        lines.Add(message.Link);
        return string.Join('\n', lines);
    }

    public static string Duration(int seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));

        return span switch
        {
            { TotalHours: >= 1 } => $"{(int)span.TotalHours} h {span.Minutes} min",
            { TotalMinutes: >= 1 } => $"{span.Minutes} min {span.Seconds} s",
            _ => $"{span.Seconds} s",
        };
    }

    // Names are typed by users. A line break would make an email subject invalid,
    // and could be used to fake extra lines in an alert.
    private static string OneLine(string value) =>
        string.Concat(value.Select(c => char.IsControl(c) || c is '\u2028' or '\u2029' ? ' ' : c));

    private static string Count(int number, string unit) => number == 1 ? $"1 {unit}" : $"{number} {unit}s";

    // With no zone, or one this system no longer knows, the time is in UTC: an alert must
    // go out either way. The offset is written out, so the time can't be misread.
    private static string When(DateTimeOffset at, TimeZoneInfo? zone)
    {
        var local = zone is null ? at.ToUniversalTime() : TimeZoneInfo.ConvertTime(at, zone);
        var offset = local.Offset == TimeSpan.Zero
            ? "UTC"
            : (local.Offset < TimeSpan.Zero ? "UTC-" : "UTC+")
                + local.Offset.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

        return $"{local.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)} {offset}";
    }
}

/// <summary>The JSON sent to webhook channels, in the shape SPEC section 7 shows.</summary>
public static class WebhookPayload
{
    public const string SignatureHeader = "X-PingWatch-Signature";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static byte[] Serialize(AlertMessage message)
    {
        var recovered = message.Event == AlertEvent.Recovered;

        return JsonSerializer.SerializeToUtf8Bytes(
            new Body(
                EventName(message.Event),
                new MonitorBody(message.Monitor.Id, message.Monitor.Name, message.Monitor.Target),
                message.Incident is { } incident
                    ? new IncidentBody(
                        incident.Id,
                        Timestamp(incident.StartedAt),
                        incident.Cause,
                        recovered && incident.ResolvedAt is { } resolvedAt ? Timestamp(resolvedAt) : null,
                        recovered ? incident.DurationSec : null)
                    : null,
                message.Certificate is { } certificate
                    ? new CertificateBody(Timestamp(certificate.ExpiresAt), certificate.DaysLeft)
                    : null,
                Timestamp(message.SentAt)),
            Options);
    }

    /// <summary>
    /// HMAC-SHA256 of the exact bytes sent. Receivers compute the same over the raw body.
    /// The body includes sentAt, so they can also reject old, replayed requests.
    /// </summary>
    public static string Signature(string secret, byte[] body) =>
        "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    private static string EventName(AlertEvent alertEvent) => alertEvent switch
    {
        AlertEvent.Down => "monitor.down",
        AlertEvent.StillDown => "monitor.still_down",
        AlertEvent.Recovered => "monitor.up",
        AlertEvent.SslExpiring => "monitor.ssl_expiring",
        AlertEvent.Test => "monitor.test",
        _ => throw new ArgumentOutOfRangeException(nameof(alertEvent), alertEvent, null),
    };

    private static string Timestamp(DateTimeOffset at) =>
        at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private sealed record Body(
        string Event, MonitorBody Monitor, IncidentBody? Incident, CertificateBody? Certificate, string SentAt);

    private sealed record MonitorBody(Guid Id, string Name, string Url);

    private sealed record IncidentBody(
        Guid Id, string StartedAt, string Cause, string? ResolvedAt, int? DurationSec);

    private sealed record CertificateBody(string ExpiresAt, int DaysLeft);
}

/// <summary>Bodies for Slack and Discord incoming webhooks.</summary>
public static class ChatPayload
{
    private const int DiscordLimit = 2_000;

    // Slack reads <...> as links and mentions such as <!channel>, so all three must be escaped.
    public static byte[] Slack(AlertMessage message) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        text = Text(message).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;"),
    });

    public static byte[] Discord(AlertMessage message)
    {
        var text = Text(message);

        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            content = text.Length <= DiscordLimit ? text : text[..DiscordLimit],
            // Without this, a monitor named "@everyone" would ping the whole server.
            allowed_mentions = new { parse = Array.Empty<string>() },
        });
    }

    private static string Text(AlertMessage message) =>
        $"{AlertText.Title(message)}\n{AlertText.Details(message)}";
}
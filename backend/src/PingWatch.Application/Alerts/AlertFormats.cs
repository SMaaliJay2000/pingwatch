using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>The words of an alert, shared by email and the chat channels.</summary>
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

    public static string Details(AlertMessage message) =>
        string.Join('\n', [.. Lines(message), message.Link]);

    /// <summary>The lines of <see cref="Details"/> without the link that ends it.</summary>
    public static IReadOnlyList<string> Lines(AlertMessage message)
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

        return lines;
    }

    /// <summary>What a monitor watches, in a few words.</summary>
    public static string Target(UptimeMonitor monitor) => monitor switch
    {
        // Never its address: anyone who can read the alert could then ping it.
        { Type: MonitorType.Heartbeat, RunsAtSetTimes: true } => "Heartbeat, expected " + HeartbeatSchedule.Describe(
            monitor.ScheduleTimeZone!, monitor.ScheduleDays ?? HeartbeatSchedule.EveryDay, monitor.ScheduleMinutes!),
        { Type: MonitorType.Heartbeat } => $"Heartbeat, expected every {Period(monitor.IntervalSec)}",
        _ => monitor.Url ?? $"{monitor.Host}:{monitor.Port}",
    };

    // The largest unit that divides it exactly.
    private static string Period(int seconds) => seconds switch
    {
        _ when seconds % 86_400 == 0 => Count(seconds / 86_400, "day"),
        _ when seconds % 3_600 == 0 => Count(seconds / 3_600, "hour"),
        _ when seconds % 60 == 0 => Count(seconds / 60, "minute"),
        _ => Count(seconds, "second"),
    };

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

/// <summary>Bodies for Slack, Discord and Microsoft Teams webhooks.</summary>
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

    // The Adaptive Card message that a Teams workflow expects. Teams reads Markdown in a
    // TextBlock, so a monitor's name could become a link: a RichTextBlock shows text as it
    // is. A mention would need a list of who is mentioned, which is never sent.
    public static byte[] Teams(AlertMessage message)
    {
        var title = TeamsLine(new { type = "TextRun", text = AlertText.Title(message), weight = "Bolder" });
        var lines = AlertText.Lines(message)
            .Select((line, index) => TeamsLine(
                new { type = "TextRun", text = line }, index == 0 ? "Default" : "None"));

        var card = new Dictionary<string, object>
        {
            ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
            ["type"] = "AdaptiveCard",
            ["version"] = "1.2",
            ["body"] = (object[])[title, .. lines],
            ["actions"] = new[] { new { type = "Action.OpenUrl", title = "Open in PingWatch", url = message.Link } },
        };

        return JsonSerializer.SerializeToUtf8Bytes(new
        {
            type = "message",
            attachments = new[]
            {
                new
                {
                    contentType = "application/vnd.microsoft.card.adaptive",
                    contentUrl = (string?)null,
                    content = card,
                },
            },
        });
    }

    private static object TeamsLine(object run, string spacing = "Default") =>
        new { type = "RichTextBlock", spacing, inlines = new[] { run } };

    private static string Text(AlertMessage message) =>
        $"{AlertText.Title(message)}\n{AlertText.Details(message)}";
}
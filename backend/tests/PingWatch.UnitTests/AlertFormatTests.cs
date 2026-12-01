using System.Text;
using System.Text.Json;
using PingWatch.Application.Alerts;

namespace PingWatch.UnitTests;

public class AlertFormatTests
{
    private static readonly Guid MonitorId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid IncidentId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    // Given with an offset and a fraction, which the payload must not keep.
    private static readonly DateTimeOffset StartedAt =
        new DateTimeOffset(2026, 11, 25, 13, 45, 0, TimeSpan.FromHours(5.5)).AddMilliseconds(250);

    private static readonly DateTimeOffset SentAt = new(2026, 11, 25, 8, 15, 42, TimeSpan.Zero);

    private static AlertMessage Message(
        AlertEvent alertEvent = AlertEvent.Down, string name = "Client site", string cause = "HTTP 503",
        DateTimeOffset? resolvedAt = null, int? durationSec = null) =>
        new(
            alertEvent,
            new AlertMonitor(MonitorId, name, "https://example.com"),
            SentAt,
            "https://app.test/app/monitors/1",
            new AlertIncident(IncidentId, StartedAt, cause, resolvedAt, durationSec));

    [Fact]
    public void A_down_payload_has_exactly_the_shape_in_the_spec()
    {
        var json = Encoding.UTF8.GetString(WebhookPayload.Serialize(Message()));

        json.Should().Be(
            """{"event":"monitor.down","monitor":{"id":"11111111-1111-1111-1111-111111111111","name":"Client site","url":"https://example.com"},"incident":{"id":"22222222-2222-2222-2222-222222222222","startedAt":"2026-11-25T08:15:00Z","cause":"HTTP 503"},"sentAt":"2026-11-25T08:15:42Z"}""");
    }

    [Fact]
    public void A_recovery_payload_adds_when_it_ended_and_how_long_it_lasted()
    {
        var incident = Payload(Message(AlertEvent.Recovered, resolvedAt: StartedAt.AddSeconds(90), durationSec: 90))
            .GetProperty("incident");

        incident.GetProperty("resolvedAt").GetString().Should().Be("2026-11-25T08:16:30Z");
        incident.GetProperty("durationSec").GetInt32().Should().Be(90);
    }

    [Theory]
    [InlineData(AlertEvent.Down, "monitor.down")]
    [InlineData(AlertEvent.StillDown, "monitor.still_down")]
    [InlineData(AlertEvent.Recovered, "monitor.up")]
    [InlineData(AlertEvent.Test, "monitor.test")]
    public void Each_event_has_its_own_name(AlertEvent alertEvent, string expected)
    {
        Payload(Message(alertEvent)).GetProperty("event").GetString().Should().Be(expected);
    }

    [Theory]
    [InlineData(AlertEvent.Down)]
    [InlineData(AlertEvent.StillDown)]
    public void A_late_down_alert_does_not_claim_the_incident_is_resolved(AlertEvent alertEvent)
    {
        var message = Message(alertEvent, resolvedAt: StartedAt.AddMinutes(1), durationSec: 60);

        Payload(message).GetProperty("incident").EnumerateObject().Select(p => p.Name)
            .Should().Equal("id", "startedAt", "cause");
    }

    [Fact]
    public void An_ssl_payload_describes_the_certificate_instead_of_an_incident()
    {
        var payload = Payload(Message() with
        {
            Event = AlertEvent.SslExpiring,
            Incident = null,
            Certificate = new AlertCertificate(SentAt.AddDays(7), 7),
        });

        payload.EnumerateObject().Select(p => p.Name)
            .Should().Equal("event", "monitor", "certificate", "sentAt");
        payload.GetProperty("event").GetString().Should().Be("monitor.ssl_expiring");
        payload.GetProperty("certificate").GetProperty("daysLeft").GetInt32().Should().Be(7);
        payload.GetProperty("certificate").GetProperty("expiresAt").GetString()
            .Should().Be("2026-12-02T08:15:42Z");
    }

    [Fact]
    public void The_signature_is_hmac_sha256_of_the_body()
    {
        // A published HMAC-SHA256 test value.
        var signature = WebhookPayload.Signature(
            "key", Encoding.UTF8.GetBytes("The quick brown fox jumps over the lazy dog"));

        signature.Should().Be("sha256=f7bc83f430538424b13298e6aa6fb143ef4d59a14946175997479dbc2d1a3cd8");
        WebhookPayload.SignatureHeader.Should().Be("X-PingWatch-Signature");
    }

    [Fact]
    public void Slack_text_cannot_carry_mentions_or_hidden_links()
    {
        var body = ChatPayload.Slack(Message(name: "<!channel> & <https://evil.test|click>"));

        var text = JsonDocument.Parse(body).RootElement.GetProperty("text").GetString();
        text.Should().Contain("&lt;!channel&gt; &amp; &lt;https://evil.test|click&gt;")
            .And.NotContain("<").And.NotContain(">");
    }

    [Fact]
    public void Discord_messages_ping_nobody_and_fit_the_length_limit()
    {
        var body = JsonDocument
            .Parse(ChatPayload.Discord(Message(name: "@everyone", cause: new string('x', 5_000))))
            .RootElement;

        body.GetProperty("allowed_mentions").GetProperty("parse").GetArrayLength().Should().Be(0);
        body.GetProperty("content").GetString().Should().HaveLength(2_000).And.StartWith("DOWN: @everyone");
    }

    [Fact]
    public void A_teams_message_is_an_adaptive_card_in_the_envelope_a_workflow_expects()
    {
        var message = Message();

        var body = JsonDocument.Parse(ChatPayload.Teams(message)).RootElement;

        body.GetProperty("type").GetString().Should().Be("message");
        var attachment = body.GetProperty("attachments").EnumerateArray().Single();
        attachment.GetProperty("contentType").GetString().Should().Be("application/vnd.microsoft.card.adaptive");
        attachment.GetProperty("contentUrl").ValueKind.Should().Be(JsonValueKind.Null);
        var card = attachment.GetProperty("content");
        card.GetProperty("$schema").GetString().Should().Be("http://adaptivecards.io/schemas/adaptive-card.json");
        card.GetProperty("type").GetString().Should().Be("AdaptiveCard");
        card.GetProperty("version").GetString().Should().Be("1.2");

        Runs(card).Select(run => run.GetProperty("text").GetString())
            .Should().Equal([AlertText.Title(message), .. AlertText.Lines(message)]);
        Runs(card).First().GetProperty("weight").GetString().Should().Be("Bolder");

        var action = card.GetProperty("actions").EnumerateArray().Single();
        action.GetProperty("type").GetString().Should().Be("Action.OpenUrl");
        action.GetProperty("url").GetString().Should().Be(message.Link);
    }

    [Fact]
    public void Teams_shows_a_name_as_it_is_and_mentions_nobody()
    {
        const string Name = "**bold** [click](https://evil.test) <at>General</at> @everyone";

        var json = Encoding.UTF8.GetString(ChatPayload.Teams(Message(name: Name)));

        var card = JsonDocument.Parse(json).RootElement.GetProperty("attachments")[0].GetProperty("content");
        // Teams reads Markdown in a TextBlock but not in a RichTextBlock.
        card.GetProperty("body").EnumerateArray()
            .Should().OnlyContain(block => block.GetProperty("type").GetString() == "RichTextBlock");
        Runs(card).First().GetProperty("text").GetString().Should().Be($"DOWN: {Name}");
        // A mention takes effect only with an entry in msteams.entities.
        json.Should().NotContain("msteams").And.NotContain("entities");
    }

    [Fact]
    public void The_longest_teams_message_stays_under_the_size_limit()
    {
        // The longest name and address, and a cause far longer than checks write, all in
        // characters that JSON writes at six bytes each.
        var message = Message(name: new string('é', 200), cause: new string('é', 600)) with
        {
            Monitor = new AlertMonitor(MonitorId, new string('é', 200), new string('é', 2048)),
        };

        ChatPayload.Teams(message).Length.Should().BeLessThan(28 * 1024);
    }

    [Fact]
    public void The_text_ends_with_the_link_and_the_lines_leave_it_out()
    {
        var message = Message();

        AlertText.Details(message).Should().Be(string.Join('\n', AlertText.Lines(message)) + "\n" + message.Link);
        AlertText.Lines(message).Should().NotContain(message.Link);
    }

    private static IEnumerable<JsonElement> Runs(JsonElement card) =>
        card.GetProperty("body").EnumerateArray().Select(block => block.GetProperty("inlines")[0]);

    [Fact]
    public void A_name_with_line_breaks_stays_on_one_line()
    {
        var message = Message(name: "a\r\nBcc: x@y.z\u2028b\tc");

        AlertText.Title(message).Should().Be("DOWN: a  Bcc: x@y.z b c");
        AlertText.Details(message).Split('\n').Should().HaveCount(4);
    }

    [Fact]
    public void The_text_gives_the_cause_times_and_a_link_to_the_monitor()
    {
        AlertText.Details(Message(AlertEvent.Recovered, durationSec: 3_900)).Should().Be(
            "Target: https://example.com\n"
            + "Cause: HTTP 503\n"
            + "Started: 2026-11-25 08:15 UTC\n"
            + "Was down for: 1 h 5 min\n"
            + "https://app.test/app/monitors/1");
    }

    [Fact]
    public void A_reminder_says_how_long_it_has_been_down()
    {
        var message = Message(AlertEvent.StillDown) with { SentAt = StartedAt.AddMinutes(60) };

        AlertText.Title(message).Should().Be("Still down: Client site");
        AlertText.Details(message).Should().Contain("Down for: 1 h 0 min");
    }

    [Theory]
    [InlineData(14, "SSL certificate expires in 14 days: Client site")]
    [InlineData(1, "SSL certificate expires in 1 day: Client site")]
    [InlineData(0, "SSL certificate expires within a day: Client site")]
    public void An_ssl_title_counts_the_days(int daysLeft, string expected)
    {
        var message = Message(AlertEvent.SslExpiring) with { Certificate = new AlertCertificate(SentAt, daysLeft) };

        AlertText.Title(message).Should().Be(expected);
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(59, "59 s")]
    [InlineData(200, "3 min 20 s")]
    [InlineData(90_000, "25 h 0 min")]
    public void Durations_are_readable(int seconds, string expected)
    {
        AlertText.Duration(seconds).Should().Be(expected);
    }

    private static JsonElement Payload(AlertMessage message) =>
        JsonDocument.Parse(WebhookPayload.Serialize(message)).RootElement;
}

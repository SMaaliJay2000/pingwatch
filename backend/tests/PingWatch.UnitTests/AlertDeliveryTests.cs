using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PingWatch.Application.Alerts;
using PingWatch.Application.Auth;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

public class AlertDeliveryTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    private readonly IAlertStore _store = Substitute.For<IAlertStore>();
    private readonly IAlertSender _sender = Substitute.For<IAlertSender>();
    private readonly IChannelProtector _protector = Substitute.For<IChannelProtector>();

    private readonly AlertChannel _channel = new()
    {
        Type = AlertChannelType.Webhook,
        ConfigJson = "ciphertext",
    };

    private readonly UptimeMonitor _monitor = new()
    {
        Name = "Site",
        Url = "https://example.com",
        Status = MonitorStatus.Down,
    };

    private readonly Incident _incident = new() { Cause = "HTTP 503", StartedAt = Now.AddHours(-2) };

    private PlanTier _plan = PlanTier.Pro;
    private bool _linked = true;

    public AlertDeliveryTests()
    {
        _sender.Type.Returns(_ => _channel.Type);
        _protector.Unprotect("ciphertext").Returns(new ChannelConfig(Url: "https://hooks.test"));
        _store.LoadContextAsync(Arg.Any<AlertDelivery>(), Arg.Any<CancellationToken>())
            .Returns(_ => new DeliveryContext(_channel, _monitor, _incident, _plan, _linked));
    }

    [Fact]
    public async Task A_sent_alert_is_recorded_and_logged()
    {
        var delivery = Delivery(DeliveryKind.Down);

        await DeliverAsync(delivery);

        await _sender.Received(1).SendAsync(
            Arg.Is<ChannelConfig>(c => c.Url == "https://hooks.test"),
            Arg.Is<AlertMessage>(m => m.Event == AlertEvent.Down
                && m.Monitor.Name == "Site"
                && m.Incident!.Cause == "HTTP 503"
                && m.Link == $"https://app.test/app/monitors/{_monitor.Id}"),
            Arg.Any<CancellationToken>());
        var (status, attempts, _, log) = Recorded();
        status.Should().Be(DeliveryStatus.Sent);
        attempts.Should().Be(1);
        log.Success.Should().BeTrue();
        log.Error.Should().BeNull();
        log.Type.Should().Be(AlertType.Down);
        log.SentAt.Should().Be(Now);
        (log.AccountId, log.MonitorId, log.ChannelId, log.IncidentId).Should().Be(
            (delivery.AccountId, delivery.MonitorId, delivery.ChannelId, delivery.IncidentId));
    }

    [Theory]
    [InlineData(0, DeliveryStatus.Pending, 30)]
    [InlineData(1, DeliveryStatus.Pending, 120)]
    [InlineData(2, DeliveryStatus.Pending, 600)]
    [InlineData(3, DeliveryStatus.Failed, 0)]
    public async Task Every_failed_attempt_is_logged_and_backed_off(
        int attemptsSoFar, DeliveryStatus expected, int retryInSeconds)
    {
        Fails(new AlertSendException("The endpoint answered HTTP 500."));

        await DeliverAsync(Delivery(DeliveryKind.Down, attemptsSoFar));

        var (status, attempts, nextAttemptAt, log) = Recorded();
        status.Should().Be(expected);
        attempts.Should().Be(attemptsSoFar + 1);
        nextAttemptAt.Should().Be(Now.AddSeconds(retryInSeconds));
        log.Success.Should().BeFalse();
        log.Error.Should().Be("The endpoint answered HTTP 500.");
    }

    [Fact]
    public async Task An_unexpected_error_is_retried_without_logging_its_text()
    {
        _protector.Unprotect("ciphertext").Returns<ChannelConfig>(
            _ => throw new InvalidOperationException("key ring at C:\\secret is missing"));

        await DeliverAsync(Delivery(DeliveryKind.Down));

        var (status, _, _, log) = Recorded();
        status.Should().Be(DeliveryStatus.Pending);
        log.Error.Should().Be("The alert could not be sent.");
    }

    [Fact]
    public async Task A_shutdown_records_nothing_so_the_alert_is_tried_again()
    {
        using var shutdown = new CancellationTokenSource();
        _sender.SendAsync(default!, default!, default).ReturnsForAnyArgs(_ =>
        {
            shutdown.Cancel();
            return Task.FromCanceled(shutdown.Token);
        });

        var deliver = () => Processor.DeliverAsync(Delivery(DeliveryKind.Down), shutdown.Token);

        await deliver.Should().ThrowAsync<OperationCanceledException>();
        _store.ReceivedCalls().Select(c => c.GetMethodInfo().Name).Should().Equal("LoadContextAsync");
    }

    [Theory]
    [InlineData("paused")]
    [InlineData("unlinked")]
    [InlineData("downgraded")]
    [InlineData("unverified email")]
    [InlineData("gone")]
    public async Task An_alert_that_is_no_longer_wanted_is_cancelled(string reason)
    {
        switch (reason)
        {
            case "paused":
                _monitor.Status = MonitorStatus.Paused;
                break;
            case "unlinked":
                _linked = false;
                break;
            case "downgraded":
                _plan = PlanTier.Free;
                break;
            case "unverified email":
                _channel.Type = AlertChannelType.Email;
                break;
            case "gone":
                _store.LoadContextAsync(Arg.Any<AlertDelivery>(), Arg.Any<CancellationToken>())
                    .Returns((DeliveryContext?)null);
                break;
        }

        await AssertCancelledAsync(Delivery(DeliveryKind.Down));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task A_reminder_is_dropped_once_resolved_or_switched_off(bool resolved, bool sendReminders)
    {
        if (resolved)
        {
            _incident.ResolvedAt = Now;
        }

        _channel.SendReminders = sendReminders;

        await AssertCancelledAsync(Delivery(DeliveryKind.Reminder));
    }

    [Theory]
    [InlineData(DeliveryKind.Down, AlertEvent.Down)]
    [InlineData(DeliveryKind.Up, AlertEvent.Recovered)]
    public async Task Down_and_recovery_alerts_go_out_even_after_recovery_with_reminders_off(
        DeliveryKind kind, AlertEvent expected)
    {
        _incident.ResolvedAt = Now;
        _channel.SendReminders = false;

        await DeliverAsync(Delivery(kind));

        await _sender.Received(1).SendAsync(
            Arg.Any<ChannelConfig>(), Arg.Is<AlertMessage>(m => m.Event == expected), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_verified_email_channel_gets_alerts_on_the_free_plan()
    {
        _plan = PlanTier.Free;
        _channel.Type = AlertChannelType.Email;
        _channel.IsVerified = true;

        await DeliverAsync(Delivery(DeliveryKind.Down));

        Recorded().Status.Should().Be(DeliveryStatus.Sent);
    }

    private AlertDeliveryProcessor Processor => new(
        _store, [_sender], _protector, new AuthLinkOptions("https://app.test/"), new ManualTime(Now),
        NullLogger<AlertDeliveryProcessor>.Instance);

    private Task DeliverAsync(AlertDelivery delivery) => Processor.DeliverAsync(delivery, CancellationToken.None);

    private void Fails(Exception exception) =>
        _sender.SendAsync(default!, default!, default).ReturnsForAnyArgs(Task.FromException(exception));

    private async Task AssertCancelledAsync(AlertDelivery delivery)
    {
        await DeliverAsync(delivery);

        await _sender.DidNotReceiveWithAnyArgs().SendAsync(default!, default!, default);
        await _store.Received(1).CancelAsync(delivery.Id, Arg.Any<CancellationToken>());
        await _store.DidNotReceiveWithAnyArgs()
            .RecordAttemptAsync(default, default, default, default, default!, default);
    }

    private (DeliveryStatus Status, int Attempts, DateTimeOffset NextAttemptAt, AlertLogEntry Log) Recorded()
    {
        var arguments = _store.ReceivedCalls()
            .Single(c => c.GetMethodInfo().Name == nameof(IAlertStore.RecordAttemptAsync))
            .GetArguments();

        return ((DeliveryStatus)arguments[1]!, (int)arguments[2]!, (DateTimeOffset)arguments[3]!,
            (AlertLogEntry)arguments[4]!);
    }

    private AlertDelivery Delivery(DeliveryKind kind, int attempts = 0) => new()
    {
        AccountId = Guid.NewGuid(),
        MonitorId = _monitor.Id,
        ChannelId = _channel.Id,
        IncidentId = _incident.Id,
        Kind = kind,
        DedupeKey = "key",
        Attempts = attempts,
    };
}

public class ChannelValidatorTests
{
    [Theory]
    [InlineData("ops@example.com", true)]
    [InlineData("a@example.com,b@example.com", false)]
    [InlineData("a@example.com; b@example.com", false)]
    [InlineData("Boss <a@example.com>", false)]
    [InlineData("a@example.com\r\nBcc: b@example.com", false)]
    [InlineData("not an address", false)]
    [InlineData(null, false)]
    public void An_email_channel_takes_exactly_one_address(string? email, bool valid)
    {
        IsValid(new ChannelRequest(AlertChannelType.Email, Email: email)).Should().Be(valid);
    }

    [Theory]
    [InlineData(AlertChannelType.Webhook, "https://example.com/hook?key=1", true)]
    [InlineData(AlertChannelType.Webhook, "http://example.com:8080/", true)]
    [InlineData(AlertChannelType.Webhook, "ftp://example.com/", false)]
    [InlineData(AlertChannelType.Webhook, "https://user:pass@example.com/", false)]
    [InlineData(AlertChannelType.Webhook, "example.com/hook", false)]
    [InlineData(AlertChannelType.Webhook, null, false)]
    [InlineData(AlertChannelType.Slack, "https://hooks.slack.com/services/T0/B0/x", true)]
    [InlineData(AlertChannelType.Slack, "http://hooks.slack.com/services/T0/B0/x", false)]
    [InlineData(AlertChannelType.Slack, "https://hooks.slack.com.evil.test/services/x", false)]
    [InlineData(AlertChannelType.Slack, "https://example.com/services/x", false)]
    [InlineData(AlertChannelType.Discord, "https://discord.com/api/webhooks/1/x", true)]
    [InlineData(AlertChannelType.Discord, "https://discordapp.com/api/webhooks/1/x", true)]
    [InlineData(AlertChannelType.Discord, "https://discord.com/channels/1", false)]
    [InlineData(AlertChannelType.Discord, "https://evil.test/api/webhooks/1/x", false)]
    [InlineData(AlertChannelType.Teams,
        "https://default0000.1a.environment.api.powerplatform.com:443/powerautomate/automations/direct/workflows/"
        + "0a1b/triggers/manual/paths/invoke?api-version=1&sp=%2Ftriggers%2Fmanual%2Frun&sv=1.0&sig=abc", true)]
    [InlineData(AlertChannelType.Teams,
        "https://prod-12.westus.logic.azure.com:443/workflows/0a1b/triggers/manual/paths/invoke?sig=abc", true)]
    [InlineData(AlertChannelType.Teams, "HTTPS://X.ENVIRONMENT.API.POWERPLATFORM.COM/workflows/1?sig=a", true)]
    [InlineData(AlertChannelType.Teams, "http://x.environment.api.powerplatform.com/workflows/1?sig=a", false)]
    // The retired Office 365 connector, and a link to a channel rather than to a webhook.
    [InlineData(AlertChannelType.Teams, "https://contoso.webhook.office.com/webhookb2/a/IncomingWebhook/b", false)]
    [InlineData(AlertChannelType.Teams, "https://teams.microsoft.com/l/channel/19%3Aabc/General", false)]
    [InlineData(AlertChannelType.Teams, "https://x.logic.azure.com.evil.test/workflows/1", false)]
    [InlineData(AlertChannelType.Teams, "https://evilapi.powerplatform.com/workflows/1", false)]
    [InlineData(AlertChannelType.Teams, "https://evil.test/?u=.logic.azure.com", false)]
    [InlineData(AlertChannelType.Teams, "https://user:pass@x.logic.azure.com/workflows/1", false)]
    [InlineData(AlertChannelType.Teams, null, false)]
    public void Each_url_channel_takes_its_own_kind_of_url(AlertChannelType type, string? url, bool valid)
    {
        IsValid(new ChannelRequest(type, Url: url)).Should().Be(valid);
    }

    [Theory]
    [InlineData(AlertChannelType.Telegram)]
    [InlineData(AlertChannelType.Sms)]
    [InlineData(null)]
    [InlineData((AlertChannelType)99)]
    public void Types_that_are_not_available_are_refused(AlertChannelType? type)
    {
        IsValid(new ChannelRequest(type, Email: "a@example.com", Url: "https://example.com")).Should().BeFalse();
    }

    private static bool IsValid(ChannelRequest request) => ChannelValidator.Instance.Validate(request).IsValid;
}

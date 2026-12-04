using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Application.Email;
using PingWatch.Domain;
using PingWatch.Infrastructure.Alerts;
using PingWatch.Infrastructure.Checks;
using static PingWatch.UnitTests.CheckTestSupport;

namespace PingWatch.UnitTests;

public class AlertSenderTests
{
    private static readonly AlertMessage Down = new(
        AlertEvent.Down,
        new AlertMonitor(Guid.NewGuid(), "Client site", "https://example.com"),
        DateTimeOffset.UtcNow,
        "https://app.test/app/monitors/1",
        new AlertIncident(Guid.NewGuid(), DateTimeOffset.UtcNow, "HTTP 503"));

    [Fact]
    public async Task A_webhook_gets_the_payload_signed_with_its_secret()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        await using var services = Senders();

        await SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url(), Secret: "s3cret"));

        var request = server.Received.Single();
        request.Line.Should().Be("POST /");
        request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
        request.Headers["User-Agent"].Should().Be("PingWatch/1.0");
        request.Body.Should().Be(Encoding.UTF8.GetString(WebhookPayload.Serialize(Down)));
        // As a receiver would check it: over the bytes that arrived.
        var expected = HMACSHA256.HashData("s3cret"u8.ToArray(), Encoding.UTF8.GetBytes(request.Body));
        request.Headers["X-PingWatch-Signature"].Should().Be("sha256=" + Convert.ToHexStringLower(expected));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_webhook_without_a_secret_is_not_signed(string? secret)
    {
        await using var server = new TestHttpServer(_ => new Reply(204));
        await using var services = Senders();

        await SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url(), Secret: secret));

        server.Received.Single().Headers.Should().NotContainKey("X-PingWatch-Signature");
    }

    [Theory]
    [InlineData(AlertChannelType.Slack, "text")]
    [InlineData(AlertChannelType.Discord, "content")]
    public async Task Chat_channels_get_a_formatted_message(AlertChannelType type, string property)
    {
        await using var server = new TestHttpServer(_ => new Reply());
        await using var services = Senders();

        await SendAsync(services, type, new ChannelConfig(Url: server.Url("/hook")));

        var request = server.Received.Single();
        request.Line.Should().Be("POST /hook");
        JsonDocument.Parse(request.Body).RootElement.GetProperty(property).GetString()
            .Should().StartWith("DOWN: Client site\n");
    }

    [Fact]
    public async Task A_teams_workflow_gets_the_card_at_its_exact_address()
    {
        // A workflow answers 202. Its address is signed, so the query must arrive unchanged.
        await using var server = new TestHttpServer(_ => new Reply(202));
        await using var services = Senders();
        const string Path = "/workflows/1/invoke?api-version=1&sp=%2Ftriggers%2Fmanual%2Frun&sig=a-b_c";

        await SendAsync(services, AlertChannelType.Teams, new ChannelConfig(Url: server.Url(Path)));

        var request = server.Received.Single();
        request.Line.Should().Be($"POST {Path}");
        request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
        request.Body.Should().Be(Encoding.UTF8.GetString(ChatPayload.Teams(Down)));
    }

    [Theory]
    [InlineData(404)]
    [InlineData(500)]
    public async Task An_error_status_is_a_failed_delivery(int status)
    {
        await using var server = new TestHttpServer(_ => new Reply(status, Body: "secret details"));
        await using var services = Senders();

        var send = () => SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url()));

        (await send.Should().ThrowAsync<AlertSendException>())
            .WithMessage($"The endpoint answered HTTP {status}.");
    }

    [Theory]
    [InlineData(302)]
    [InlineData(307)]
    public async Task A_redirect_is_not_followed(int status)
    {
        await using var server = new TestHttpServer(
            path => path == "/" ? new Reply(status, Location: "/elsewhere") : new Reply());
        await using var services = Senders();

        var send = () => SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url()));

        await send.Should().ThrowAsync<AlertSendException>();
        server.Requests.Should().Equal("POST /");
    }

    [Theory]
    [InlineData(AlertChannelType.Webhook)]
    [InlineData(AlertChannelType.Slack)]
    [InlineData(AlertChannelType.Discord)]
    [InlineData(AlertChannelType.Teams)]
    public async Task Alerts_cannot_reach_internal_addresses(AlertChannelType type)
    {
        await using var server = new TestHttpServer(_ => new Reply());
        // The real guard, with its normal rules.
        await using var services = Senders(new SsrfGuard(new FakeDns()));

        var send = () => SendAsync(services, type, new ChannelConfig(Url: server.Url()));

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage(SsrfGuard.BlockedMessage);
        server.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_name_that_resolves_to_a_private_address_is_blocked()
    {
        var dns = new FakeDns().Answer("hooks.test", ["10.0.0.5"]);
        await using var services = Senders(new SsrfGuard(dns));

        var send = () => SendAsync(
            services, AlertChannelType.Webhook, new ChannelConfig(Url: "http://hooks.test/x"));

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage(SsrfGuard.BlockedMessage);
    }

    [Fact]
    public async Task A_slow_endpoint_times_out()
    {
        await using var server = new TestHttpServer(_ => new Reply(DelayMs: 5_000));
        await using var services = Senders(timeout: TimeSpan.FromMilliseconds(300));

        var send = () => SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url()));

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage("Timed out after 10 s.");
    }

    [Fact]
    public void Alerts_time_out_after_ten_seconds()
    {
        using var services = Senders();

        using var client = services.GetRequiredService<IHttpClientFactory>().CreateClient(AlertHttp.ClientName);

        client.Timeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Cancelling_is_not_reported_as_a_failed_delivery()
    {
        await using var server = new TestHttpServer(_ => new Reply(DelayMs: 5_000));
        await using var services = Senders();
        using var shutdown = new CancellationTokenSource(TimeSpan.FromMilliseconds(200));

        var send = () => SendAsync(
            services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url()), shutdown.Token);

        await send.Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Many_alerts_to_one_host_are_not_held_back_by_the_check_cap()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        // Registered as in the worker: checks and alerts together.
        await using var services = Senders(addChecks: true);

        for (var i = 0; i < 80; i++)
        {
            await SendAsync(services, AlertChannelType.Webhook, new ChannelConfig(Url: server.Url()));
        }

        server.Requests.Should().HaveCount(80);
    }

    [Fact]
    public async Task An_email_alert_has_a_subject_and_the_details()
    {
        var email = new RecordingEmail();
        await using var services = Senders(email: email);

        await SendAsync(services, AlertChannelType.Email, new ChannelConfig(Email: "ops@example.com"));

        var sent = email.Sent.Single();
        sent.To.Should().Be("ops@example.com");
        sent.Subject.Should().Be("[PingWatch] DOWN: Client site");
        sent.TextBody.Should().Be(AlertText.Details(Down));
    }

    [Fact]
    public async Task A_mail_failure_does_not_repeat_the_servers_message()
    {
        var email = new RecordingEmail { Error = new InvalidOperationException("relay at 10.1.2.3 refused") };
        await using var services = Senders(email: email);

        var send = () => SendAsync(services, AlertChannelType.Email, new ChannelConfig(Email: "ops@example.com"));

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage("The email could not be sent.");
    }

    [Fact]
    public async Task There_is_exactly_one_sender_for_each_type_in_use()
    {
        await using var services = Senders();

        services.GetServices<IAlertSender>().Select(s => s.Type).Should().BeEquivalentTo(
        [
            AlertChannelType.Email, AlertChannelType.Webhook, AlertChannelType.Slack, AlertChannelType.Discord,
            AlertChannelType.Teams, AlertChannelType.Telegram,
        ]);
    }

    private static Task SendAsync(
        ServiceProvider services, AlertChannelType type, ChannelConfig config,
        CancellationToken cancellationToken = default) =>
        services.GetServices<IAlertSender>().Single(s => s.Type == type)
            .SendAsync(config, Down, cancellationToken);

    /// <summary>The production registrations. By default the guard lets the test server through.</summary>
    private static ServiceProvider Senders(
        SsrfGuard? guard = null, IEmailSender? email = null, TimeSpan? timeout = null, bool addChecks = false)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        if (addChecks)
        {
            services.AddCheckEngine();
            services.Configure<CheckLimitOptions>(o => o.PerHostPerMinute = 1);
        }

        services.AddAlertSenders();
        services.AddSingleton(guard ?? new SsrfGuard(new FakeDns(), AllowTestServer));
        services.AddSingleton(email ?? new RecordingEmail());
        if (timeout is { } shorter)
        {
            services.AddHttpClient(AlertHttp.ClientName, client => client.Timeout = shorter);
        }

        return services.BuildServiceProvider();
    }

    private sealed class RecordingEmail : IEmailSender
    {
        public List<EmailMessage> Sent { get; } = [];

        public Exception? Error { get; init; }

        public Task SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            if (Error is not null)
            {
                throw Error;
            }

            Sent.Add(message);
            return Task.CompletedTask;
        }
    }
}

public class ChannelProtectorTests : IDisposable
{
    private readonly DirectoryInfo _keys = Directory.CreateTempSubdirectory("pingwatch-keys-");

    public void Dispose() => _keys.Delete(recursive: true);

    [Fact]
    public void One_process_can_read_what_another_encrypted_with_the_same_keys()
    {
        var config = new ChannelConfig(Url: "https://hooks.slack.com/services/T0/B0/token", Secret: "s3cret");
        using var api = Services();
        using var worker = Services();

        var stored = Protector(api).Protect(config);

        stored.Should().NotContain("hooks.slack.com").And.NotContain("s3cret");
        Protector(worker).Unprotect(stored).Should().Be(config);
        _keys.GetFiles("key-*.xml").Should().NotBeEmpty();
    }

    [Fact]
    public void A_confirmation_token_names_the_channel_and_address_and_cannot_be_forged()
    {
        using var services = Services();
        var protector = Protector(services);
        var channel = Guid.NewGuid();

        var token = protector.CreateVerificationToken(channel, "a|b@example.com");

        protector.ReadVerificationToken(token).Should().Be((channel, "a|b@example.com"));
        var changed = token[..^4] + (token.EndsWith("AAAA", StringComparison.Ordinal) ? "BBBB" : "AAAA");
        protector.ReadVerificationToken(changed).Should().BeNull();
        protector.ReadVerificationToken("").Should().BeNull();
        protector.ReadVerificationToken("not a token").Should().BeNull();
        // Encrypted settings are not accepted as a token.
        protector.ReadVerificationToken(protector.Protect(new ChannelConfig(Email: "a@example.com")))
            .Should().BeNull();
    }

    [Fact]
    public void Outside_development_a_key_folder_is_required()
    {
        var add = () => new ServiceCollection()
            .AddChannelProtection(new ConfigurationBuilder().Build(), isDevelopment: false);

        add.Should().Throw<InvalidOperationException>().WithMessage("*DataProtection:KeysPath*");
    }

    [Fact]
    public void Outside_development_a_certificate_is_required()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [AlertingRegistration.KeysPathSetting] = _keys.FullName,
            })
            .Build();

        var add = () => new ServiceCollection().AddChannelProtection(configuration, isDevelopment: false);

        add.Should().Throw<InvalidOperationException>().WithMessage("*DataProtection:CertificatePath*");
    }

    private static IChannelProtector Protector(ServiceProvider services) =>
        services.GetRequiredService<IChannelProtector>();

    // One certificate for the test, as the API and the worker share one.
    private Dictionary<string, string?>? _settings;

    private ServiceProvider Services()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(_settings ??= TestCertificate.KeySettings(_keys))
            .Build();

        return new ServiceCollection()
            .AddLogging()
            .AddChannelProtection(configuration, isDevelopment: false)
            .BuildServiceProvider();
    }
}

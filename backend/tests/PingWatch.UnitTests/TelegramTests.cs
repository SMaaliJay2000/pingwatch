using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using PingWatch.Application.Alerts;
using PingWatch.Application.Email;
using PingWatch.Domain;
using PingWatch.Infrastructure;
using PingWatch.Infrastructure.Alerts;
using PingWatch.Infrastructure.Checks;
using static PingWatch.UnitTests.CheckTestSupport;

namespace PingWatch.UnitTests;

public class TelegramLinkTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_code_names_the_channel_and_fits_telegrams_limit()
    {
        var id = Guid.NewGuid();
        var secret = TelegramLink.NewSecret();

        var payload = TelegramLink.Payload(id, secret);

        payload.Length.Should().BeLessThanOrEqualTo(64);
        // Only what Telegram accepts in a start parameter.
        payload.Should().MatchRegex("^[A-Za-z0-9_-]+$");
        TelegramLink.Parse(payload).Should().Be((id, secret));
    }

    [Fact]
    public void Codes_are_not_repeated()
    {
        Enumerable.Range(0, 200).Select(_ => TelegramLink.NewSecret()).Distinct().Should().HaveCount(200);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("hello")]
    // The right length, but the id isn't one.
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz_abcdefghijklmnop")]
    public void Something_that_is_not_a_code_is_refused(string? payload)
    {
        TelegramLink.Parse(payload).Should().BeNull();
    }

    [Fact]
    public void A_code_with_characters_telegram_would_not_send_is_refused()
    {
        var payload = TelegramLink.Payload(Guid.NewGuid(), "abcdefghijklmno!");

        TelegramLink.Parse(payload).Should().BeNull();
    }

    [Fact]
    public void Only_the_fresh_code_the_channel_is_waiting_for_matches()
    {
        var config = new ChannelConfig(LinkSecret: "abcdefghijklmnop", LinkExpiresAt: Now.AddMinutes(1));

        TelegramLink.Matches(config, "abcdefghijklmnop", Now).Should().BeTrue();
        TelegramLink.Matches(config, "abcdefghijklmnoq", Now).Should().BeFalse();
        TelegramLink.Matches(config, "abc", Now).Should().BeFalse();
        // Expired, and used (nothing is waiting).
        TelegramLink.Matches(config, "abcdefghijklmnop", Now.AddMinutes(2)).Should().BeFalse();
        TelegramLink.Matches(new ChannelConfig(), "abcdefghijklmnop", Now).Should().BeFalse();
    }
}

public class TelegramOptionsTests
{
    [Theory]
    [InlineData("123:abc", "TheBot", true)]
    [InlineData(null, "TheBot", false)]
    [InlineData("123:abc", null, false)]
    [InlineData("  ", "TheBot", false)]
    [InlineData("123:abc", "", false)]
    public void It_is_on_only_with_a_token_and_a_name(string? token, string? bot, bool configured)
    {
        new TelegramOptions { BotToken = token, BotUsername = bot }.IsConfigured.Should().Be(configured);
    }
}

public class TelegramUpdateReaderTests
{
    private const string Bot = "PingWatchBot";

    private static string Updates(params object[] updates) => JsonSerializer.Serialize(new { ok = true, result = updates });

    private static object Message(long updateId, object chat, string text) =>
        new { update_id = updateId, message = new { message_id = 1, chat, text } };

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private static readonly object Private = new { id = 42, type = "private", first_name = "Ada", last_name = "Lovelace" };
    private static readonly object Group = new { id = -1001, type = "supergroup", title = "Ops team" };

    [Fact]
    public void A_start_with_a_code_is_read_with_the_chat()
    {
        var read = TelegramUpdateReader.Read(Updates(Message(10, Private, "/start abc_DEF-123")), Bot);

        read.Starts.Should().Equal(new TelegramStart(42, "Ada Lovelace", "abc_DEF-123"));
        read.NextOffset.Should().Be(11);
    }

    [Fact]
    public void A_start_without_a_code_has_no_payload()
    {
        TelegramUpdateReader.Read(Updates(Message(1, Private, "/start")), Bot).Starts
            .Should().Equal(new TelegramStart(42, "Ada Lovelace", null));
    }

    [Theory]
    [InlineData("/start@PingWatchBot code1")]
    [InlineData("/start@pingwatchbot code1")]
    public void In_a_group_the_command_may_name_the_bot(string text)
    {
        TelegramUpdateReader.Read(Updates(Message(1, Group, text)), Bot).Starts
            .Should().Equal(new TelegramStart(-1001, "Ops team", "code1"));
    }

    [Theory]
    [InlineData("/start@SomeOtherBot code1")]
    [InlineData("hello")]
    [InlineData("/stop")]
    [InlineData("/starting code1")]
    [InlineData("/start two codes")]
    public void Everything_else_is_skipped_but_still_counted_as_seen(string text)
    {
        var read = TelegramUpdateReader.Read(Updates(Message(7, Private, text)), Bot);

        read.Starts.Should().BeEmpty();
        read.NextOffset.Should().Be(8);
    }

    [Fact]
    public void The_next_offset_follows_the_highest_update()
    {
        var read = TelegramUpdateReader.Read(
            Updates(Message(5, Private, "/start a"), Message(9, Private, "chat"), Message(6, Private, "/start b")), Bot);

        read.Starts.Select(s => s.Payload).Should().Equal("a", "b");
        read.NextOffset.Should().Be(10);
    }

    [Theory]
    [InlineData("""{"ok":true,"result":[]}""")]
    [InlineData("""{"ok":true}""")]
    public void Nothing_new_leaves_the_offset_alone(string json)
    {
        var read = TelegramUpdateReader.Read(json, Bot);

        read.Starts.Should().BeEmpty();
        read.NextOffset.Should().BeNull();
    }

    [Fact]
    public void An_update_that_is_not_a_message_is_skipped()
    {
        var edited = Json("""{"update_id":3,"edited_message":{"text":"/start x"}}""");

        var read = TelegramUpdateReader.Read(Updates(edited), Bot);

        read.Starts.Should().BeEmpty();
        read.NextOffset.Should().Be(4);
    }

    [Theory]
    [InlineData("""{"id":1,"type":"private","first_name":"Ada"}""", "Ada")]
    [InlineData("""{"id":1,"type":"private","last_name":"Lovelace"}""", "Lovelace")]
    [InlineData("""{"id":1,"type":"private"}""", "Telegram chat")]
    [InlineData("""{"id":1,"type":"group"}""", "Telegram chat")]
    public void The_chat_gets_a_name_a_person_can_recognise(string chat, string expected)
    {
        var json = Updates(Message(1, Json(chat), "/start x"));

        TelegramUpdateReader.Read(json, Bot).Starts.Single().ChatName.Should().Be(expected);
    }

    [Fact]
    public void Control_characters_and_padding_are_dropped_from_the_name()
    {
        var chat = new { id = 1, type = "group", title = "  Ops team " };

        TelegramUpdateReader.Read(Updates(Message(1, chat, "/start x")), Bot).Starts.Single().ChatName
            .Should().Be("Ops team");
    }

    [Fact]
    public void A_very_long_name_is_cut()
    {
        var chat = new { id = 1, type = "group", title = new string('x', 500) };

        TelegramUpdateReader.Read(Updates(Message(1, chat, "/start x")), Bot).Starts.Single().ChatName
            .Should().HaveLength(100);
    }
}

public class TelegramApiTests
{
    private const string Token = "123456:SECRET-bot-token";

    private static ServiceProvider Services(TestHttpServer server, TelegramOptions? options = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAlertSenders();
        services.AddSingleton(new SsrfGuard(new FakeDns(), AllowTestServer));
        services.AddSingleton(Substitute.For<IEmailSender>());
        services.AddSingleton(options ?? new TelegramOptions
        {
            BotToken = Token,
            BotUsername = "PingWatchBot",
            ApiBase = server.Url(),
        });

        return services.BuildServiceProvider();
    }

    private static readonly AlertMessage Down = new(
        AlertEvent.Down,
        new AlertMonitor(Guid.NewGuid(), "Client site", "https://example.com"),
        DateTimeOffset.UtcNow,
        "https://app.test/app/monitors/1",
        new AlertIncident(Guid.NewGuid(), DateTimeOffset.UtcNow, "HTTP 503"));

    [Fact]
    public async Task A_message_is_sent_to_the_chat_as_plain_text()
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: """{"ok":true,"result":{}}"""));
        await using var services = Services(server);

        await services.GetRequiredService<ITelegramApi>().SendMessageAsync(-1001, "DOWN: *[x](http://evil)*", default);

        var request = server.Received.Single();
        request.Line.Should().Be($"POST /bot{Token}/sendMessage");
        request.Headers["Content-Type"].Should().Be("application/json; charset=utf-8");
        request.Headers["User-Agent"].Should().Be("PingWatch/1.0");
        var body = JsonDocument.Parse(request.Body).RootElement;
        body.GetProperty("chat_id").GetInt64().Should().Be(-1001);
        body.GetProperty("text").GetString().Should().Be("DOWN: *[x](http://evil)*");
        // Without a parse mode Telegram shows the text as it is.
        body.TryGetProperty("parse_mode", out _).Should().BeFalse();
        body.GetProperty("link_preview_options").GetProperty("is_disabled").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task A_long_message_is_cut_to_what_telegram_accepts()
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: """{"ok":true}"""));
        await using var services = Services(server);

        await services.GetRequiredService<ITelegramApi>().SendMessageAsync(1, new string('a', 6000), default);

        var text = JsonDocument.Parse(server.Received.Single().Body).RootElement.GetProperty("text").GetString()!;
        text.Should().HaveLength(4096).And.EndWith("…");
    }

    [Fact]
    public async Task The_telegram_sender_sends_the_alert_to_its_chat()
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: """{"ok":true}"""));
        await using var services = Services(server);

        await services.GetServices<IAlertSender>().Single(s => s.Type == AlertChannelType.Telegram)
            .SendAsync(new ChannelConfig(ChatId: 555, ChatName: "Ops"), Down, default);

        var body = JsonDocument.Parse(server.Received.Single().Body).RootElement;
        body.GetProperty("chat_id").GetInt64().Should().Be(555);
        body.GetProperty("text").GetString().Should().Be(ChatPayload.Text(Down)).And.StartWith("DOWN: Client site\n");
    }

    [Fact]
    public async Task A_channel_that_was_never_linked_says_so()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        await using var services = Services(server);

        var send = () => services.GetServices<IAlertSender>().Single(s => s.Type == AlertChannelType.Telegram)
            .SendAsync(new ChannelConfig(), Down, default);

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage("*isn't connected*");
        server.Received.Should().BeEmpty();
    }

    [Theory]
    [InlineData(401, "{\"ok\":false,\"description\":\"Unauthorized\"}", "rejected the PingWatch bot's credentials")]
    [InlineData(403, "{\"ok\":false,\"description\":\"Forbidden: bot was blocked by the user\"}", "won't let the bot write")]
    [InlineData(400, "{\"ok\":false,\"description\":\"Bad Request: chat not found\"}", "can't find this chat")]
    [InlineData(400, "{\"ok\":false,\"description\":\"Bad Request: group chat was upgraded to a supergroup chat\"}", "supergroup")]
    [InlineData(400, "{\"ok\":false,\"description\":\"Bad Request: something else\"}", "answered HTTP 400.")]
    [InlineData(409, "{\"ok\":false}", "Another program")]
    [InlineData(429, "{\"ok\":false,\"parameters\":{\"retry_after\":5}}", "slow down")]
    [InlineData(502, "<html>bad gateway</html>", "answered HTTP 502.")]
    public async Task A_refusal_is_explained_without_repeating_telegram_or_the_token(
        int status, string body, string expected)
    {
        await using var server = new TestHttpServer(_ => new Reply(status, body));
        await using var services = Services(server);

        var send = () => services.GetRequiredService<ITelegramApi>().SendMessageAsync(1, "hi", default);

        var failure = (await send.Should().ThrowAsync<AlertSendException>()).Which;
        failure.Message.Should().Contain(expected);
        failure.Message.Should().NotContain("SECRET").And.NotContain(server.Url()).And.NotContain("bot was blocked");
    }

    [Fact]
    public async Task Without_a_bot_nothing_is_sent()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        await using var services = Services(server, new TelegramOptions());

        var send = () => services.GetRequiredService<ITelegramApi>().SendMessageAsync(1, "hi", default);

        (await send.Should().ThrowAsync<AlertSendException>()).WithMessage("*isn't set up*");
        server.Received.Should().BeEmpty();
    }

    [Fact]
    public async Task Waiting_for_messages_asks_after_what_was_seen_and_reads_the_starts()
    {
        var answer = """{"ok":true,"result":[{"update_id":8,"message":{"chat":{"id":7,"type":"private","first_name":"Ada"},"text":"/start code"}}]}""";
        await using var server = new TestHttpServer(_ => new Reply(Body: answer));
        await using var services = Services(server);

        var updates = await services.GetRequiredService<ITelegramApi>().GetUpdatesAsync(8, 25, default);

        var request = server.Received.Single();
        request.Line.Should().Be($"POST /bot{Token}/getUpdates");
        var body = JsonDocument.Parse(request.Body).RootElement;
        body.GetProperty("offset").GetInt64().Should().Be(8);
        body.GetProperty("timeout").GetInt32().Should().Be(25);
        updates.Starts.Should().Equal(new TelegramStart(7, "Ada", "code"));
        updates.NextOffset.Should().Be(9);
    }

    [Fact]
    public async Task An_answer_that_is_not_json_is_a_failure_that_repeats_nothing()
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: "<html>oops</html>"));
        await using var services = Services(server);

        var poll = () => services.GetRequiredService<ITelegramApi>().GetUpdatesAsync(0, 1, default);

        (await poll.Should().ThrowAsync<AlertSendException>()).WithMessage("Telegram's answer could not be read.");
    }

    [Fact]
    public async Task Telegram_is_reached_through_the_ssrf_guard()
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: """{"ok":true}"""));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAlertSenders();
        // The real guard: the test server is on 127.0.0.1.
        services.AddSingleton(new SsrfGuard(new FakeDns(), SsrfGuard.IsBlockedAddress));
        services.AddSingleton(Substitute.For<IEmailSender>());
        services.AddSingleton(new TelegramOptions { BotToken = Token, BotUsername = "B", ApiBase = server.Url() });
        await using var provider = services.BuildServiceProvider();

        var send = () => provider.GetRequiredService<ITelegramApi>().SendMessageAsync(1, "hi", default);

        await send.Should().ThrowAsync<AlertSendException>();
        server.Received.Should().BeEmpty();
    }
}

public class TelegramLinkerTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private readonly ManualTime _time = new(Start);
    private readonly FakeProtector _protector = new();
    private readonly IChannelStore _channels = Substitute.For<IChannelStore>();
    private readonly ITelegramApi _telegram = Substitute.For<ITelegramApi>();
    private readonly AlertChannel _channel;
    private readonly string _payload;

    public TelegramLinkerTests()
    {
        _channel = Channel(AlertChannelType.Telegram, new ChannelConfig(
            LinkSecret: "abcdefghijklmnop", LinkExpiresAt: Start.AddMinutes(15)));
        _payload = TelegramLink.Payload(_channel.Id, "abcdefghijklmnop");
        _channels.FindForVerificationAsync(_channel.Id, Arg.Any<CancellationToken>()).Returns(_channel);
    }

    private AlertChannel Channel(AlertChannelType type, ChannelConfig config) =>
        new() { Type = type, ConfigJson = _protector.Protect(config) };

    private TelegramLinker Linker() =>
        new(_channels, _protector, _telegram, _time, NullLogger<TelegramLinker>.Instance);

    private ChannelConfig Config => _protector.Unprotect(_channel.ConfigJson);

    private string? Replied => _telegram.ReceivedCalls()
        .Where(call => call.GetMethodInfo().Name == nameof(ITelegramApi.SendMessageAsync))
        .Select(call => (string)call.GetArguments()[1]!).SingleOrDefault();

    [Fact]
    public async Task Pressing_start_with_the_code_links_the_chat_and_confirms_the_channel()
    {
        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);

        Config.Should().Be(new ChannelConfig(ChatId: 77, ChatName: "Ada"));
        _channel.IsVerified.Should().BeTrue();
        await _channels.Received(1).SaveAsync(Arg.Any<CancellationToken>());
        Replied.Should().Be(TelegramLinker.Connected);
    }

    [Fact]
    public async Task The_code_works_once()
    {
        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);
        _telegram.ClearReceivedCalls();

        await Linker().HandleStartAsync(new TelegramStart(88, "Mallory", _payload), default);

        Config.ChatId.Should().Be(77);
        Replied.Should().Be(TelegramLinker.BadLink);
    }

    [Fact]
    public async Task The_same_start_delivered_again_is_not_an_error()
    {
        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);
        _telegram.ClearReceivedCalls();

        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);

        Config.ChatId.Should().Be(77);
        Replied.Should().Be(TelegramLinker.Connected);
    }

    [Fact]
    public async Task An_expired_code_links_nothing()
    {
        _time.Advance(16 * 60);

        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);

        Config.ChatId.Should().BeNull();
        _channel.IsVerified.Should().BeFalse();
        await _channels.DidNotReceive().SaveAsync(Arg.Any<CancellationToken>());
        Replied.Should().Be(TelegramLinker.BadLink);
    }

    [Fact]
    public async Task A_wrong_code_for_a_real_channel_links_nothing()
    {
        var guess = TelegramLink.Payload(_channel.Id, "zzzzzzzzzzzzzzzz");

        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", guess), default);

        Config.ChatId.Should().BeNull();
        Replied.Should().Be(TelegramLinker.BadLink);
    }

    [Fact]
    public async Task A_channel_of_another_type_cannot_be_linked()
    {
        var webhook = Channel(AlertChannelType.Webhook, new ChannelConfig(Url: "https://example.com"));
        _channels.FindForVerificationAsync(webhook.Id, Arg.Any<CancellationToken>()).Returns(webhook);

        await Linker().HandleStartAsync(
            new TelegramStart(77, "Ada", TelegramLink.Payload(webhook.Id, "abcdefghijklmnop")), default);

        _protector.Unprotect(webhook.ConfigJson).ChatId.Should().BeNull();
        Replied.Should().Be(TelegramLinker.BadLink);
    }

    [Fact]
    public async Task A_channel_that_does_not_exist_gets_the_same_answer_as_a_wrong_code()
    {
        await Linker().HandleStartAsync(
            new TelegramStart(77, "Ada", TelegramLink.Payload(Guid.NewGuid(), "abcdefghijklmnop")), default);

        Replied.Should().Be(TelegramLinker.BadLink);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Start_alone_explains_how_to_connect(string? payload)
    {
        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", payload), default);

        Replied.Should().Be(TelegramLinker.HowToStart);
        await _channels.DidNotReceive().FindForVerificationAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_reply_that_fails_does_not_undo_the_link()
    {
        _telegram.SendMessageAsync(Arg.Any<long>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException(new AlertSendException("Telegram asked us to slow down.")));

        await Linker().HandleStartAsync(new TelegramStart(77, "Ada", _payload), default);

        Config.ChatId.Should().Be(77);
        _channel.IsVerified.Should().BeTrue();
    }

    private sealed class FakeProtector : IChannelProtector
    {
        public string Protect(ChannelConfig config) => JsonSerializer.Serialize(config);

        public ChannelConfig Unprotect(string protectedConfig) =>
            JsonSerializer.Deserialize<ChannelConfig>(protectedConfig)!;

        public string CreateVerificationToken(Guid channelId, string email) => throw new NotSupportedException();

        public (Guid ChannelId, string Email)? ReadVerificationToken(string token) => throw new NotSupportedException();
    }
}

public class ChannelDeliveryRuleTests
{
    [Theory]
    [InlineData(AlertChannelType.Email, false, false)]
    [InlineData(AlertChannelType.Email, true, true)]
    [InlineData(AlertChannelType.Telegram, false, false)]
    [InlineData(AlertChannelType.Telegram, true, true)]
    // Other types are only marked by a test alert getting through, and send either way.
    [InlineData(AlertChannelType.Webhook, false, true)]
    [InlineData(AlertChannelType.Slack, false, true)]
    public void An_address_must_have_agreed_and_a_chat_must_be_linked(
        AlertChannelType type, bool verified, bool delivers)
    {
        new AlertChannel { Type = type, ConfigJson = "", IsVerified = verified }.CanDeliver.Should().Be(delivers);
    }
}

/// <summary>The worker doesn't register the API's account services, so it must get what it needs elsewhere.</summary>
public class TelegramWorkerWiringTests
{
    [Fact]
    public void The_services_a_worker_registers_are_enough_to_link_a_chat()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        // What the worker's Program.cs registers, and nothing from AddAccountServices.
        services.AddInfrastructure("Host=localhost;Database=wiring")
            .AddAlertSenders()
            .AddChannelProtection(new ConfigurationBuilder().Build(), isDevelopment: true);
        services.AddScoped<TelegramLinker>();

        using var provider = services.BuildServiceProvider(
            new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();

        scope.ServiceProvider.GetRequiredService<TelegramLinker>().Should().NotBeNull();
    }
}

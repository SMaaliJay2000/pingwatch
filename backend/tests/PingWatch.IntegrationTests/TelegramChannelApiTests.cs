using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class TelegramChannelApiTests(ApiFactory factory)
{
    private const string Channels = "/api/v1/channels";
    private const string Token = "123456:TEST-bot-token";
    private const string Bot = "PingWatchTestBot";

    /// <summary>The same API with a bot set up, and a stand-in for Telegram that records what is sent.</summary>
    private (WebApplicationFactory<Program> Host, FakeTelegram Telegram) WithBot()
    {
        var telegram = new FakeTelegram();
        var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Telegram:BotToken", Token);
            builder.UseSetting("Telegram:BotUsername", Bot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITelegramApi>();
                services.AddSingleton<ITelegramApi>(telegram);
                // The worker's part: it is what answers when someone presses Start.
                services.AddScoped<TelegramLinker>();
            });
        });

        return (host, telegram);
    }

    private static HttpClient ClientOn(WebApplicationFactory<Program> host, TestUser user)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;

        return client;
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client)
    {
        var response = await client.PostAsJsonAsync(Channels, new { type = "telegram" });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());

        return await response.JsonAsync();
    }

    /// <summary>Someone pressing Start with the code from a link, as the worker hears it.</summary>
    private static async Task PressStartAsync(
        WebApplicationFactory<Program> host, long chatId, string name, string? payload)
    {
        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<TelegramLinker>()
            .HandleStartAsync(new TelegramStart(chatId, name, payload), default);
    }

    private static string CodeIn(JsonElement channel, string property = "telegramLink") =>
        channel.String(property).Split('=')[1];

    private static Task<JsonElement> GetAsync(HttpClient client, JsonElement channel) =>
        client.GetJsonAsync($"{Channels}/{channel.String("id")}");

    [Fact]
    public async Task A_free_account_can_add_a_telegram_channel_and_is_given_the_links()
    {
        var (host, _) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync(PlanTier.Free);

        var response = await ClientOn(host, user).PostAsJsonAsync(Channels, new { type = "telegram" });

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var text = await response.Content.ReadAsStringAsync();
        var channel = JsonDocument.Parse(text).RootElement;
        channel.String("type").Should().Be("telegram");
        channel.GetProperty("isVerified").GetBoolean().Should().BeFalse();
        channel.GetProperty("chatName").ValueKind.Should().Be(JsonValueKind.Null);
        channel.GetProperty("email").ValueKind.Should().Be(JsonValueKind.Null);
        channel.String("telegramLink").Should().StartWith($"https://t.me/{Bot}?start=");
        channel.String("telegramGroupLink").Should().StartWith($"https://t.me/{Bot}?startgroup=");
        CodeIn(channel, "telegramGroupLink").Should().Be(CodeIn(channel));
        TelegramLink.Parse(CodeIn(channel))!.Value.ChannelId.Should().Be(channel.GetProperty("id").GetGuid());
        // The bot's token is for the server alone.
        text.Should().NotContain("TEST-bot-token");
    }

    [Fact]
    public async Task Without_a_bot_on_the_server_telegram_is_refused()
    {
        var user = await factory.NewUserAsync(PlanTier.Pro);

        var response = await user.Client.PostAsJsonAsync(Channels, new { type = "telegram" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("set up on this server");
        (await user.Client.GetJsonAsync(Channels)).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task The_usage_names_the_bot_only_when_there_is_one()
    {
        var (host, _) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();

        (await ClientOn(host, user).GetJsonAsync("/api/v1/account/usage")).String("telegramBot").Should().Be(Bot);
        (await user.Client.GetJsonAsync("/api/v1/account/usage")).GetProperty("telegramBot").ValueKind
            .Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Pressing_start_links_the_chat_and_the_channel_is_then_confirmed()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);

        await PressStartAsync(host, 5551, "Ada Lovelace", CodeIn(channel));

        var linked = await GetAsync(client, channel);
        linked.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        linked.String("chatName").Should().Be("Ada Lovelace");
        linked.GetProperty("telegramLink").ValueKind.Should().Be(JsonValueKind.Null);
        linked.GetProperty("telegramGroupLink").ValueKind.Should().Be(JsonValueKind.Null);
        telegram.Sent.Should().Equal((5551L, TelegramLinker.Connected));
        // The chat is kept encrypted with the rest of the settings, and the code is gone.
        var stored = await StoredConfigAsync(host, channel);
        stored.ChatId.Should().Be(5551);
        stored.LinkSecret.Should().BeNull();
    }

    [Fact]
    public async Task A_code_cannot_link_a_second_chat_and_a_wrong_one_links_nothing()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var guessed = await CreateAsync(client);
        var used = await CreateAsync(client);

        await PressStartAsync(
            host, 1, "Guess", TelegramLink.Payload(guessed.GetProperty("id").GetGuid(), "aaaaaaaaaaaaaaaa"));
        await PressStartAsync(host, 2, "First", CodeIn(used));
        await PressStartAsync(host, 3, "Second", CodeIn(used));

        (await GetAsync(client, guessed)).GetProperty("isVerified").GetBoolean().Should().BeFalse();
        (await StoredConfigAsync(host, used)).ChatId.Should().Be(2);
        telegram.Sent.Select(m => m.Text).Should().Equal(
            TelegramLinker.BadLink, TelegramLinker.Connected, TelegramLinker.BadLink);
    }

    [Fact]
    public async Task An_expired_link_is_not_shown_and_does_not_work()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        var code = CodeIn(channel);
        await ExpireAsync(host, channel);

        var shown = await GetAsync(client, channel);
        await PressStartAsync(host, 9, "Late", code);

        shown.GetProperty("telegramLink").ValueKind.Should().Be(JsonValueKind.Null);
        shown.GetProperty("isVerified").GetBoolean().Should().BeFalse();
        (await GetAsync(client, channel)).GetProperty("isVerified").GetBoolean().Should().BeFalse();
        telegram.Sent.Should().Equal((9L, TelegramLinker.BadLink));
    }

    [Fact]
    public async Task A_new_link_replaces_the_old_one()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        var oldCode = CodeIn(channel);
        await ExpireAsync(host, channel);

        var response = await client.PostAsync($"{Channels}/{channel.String("id")}/telegram-link", null);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var renewed = await response.JsonAsync();
        var newCode = CodeIn(renewed);
        newCode.Should().NotBe(oldCode);
        await PressStartAsync(host, 4, "Old", oldCode);
        await PressStartAsync(host, 5, "New", newCode);
        telegram.Sent.Select(m => m.Text).Should().Equal(TelegramLinker.BadLink, TelegramLinker.Connected);
        (await GetAsync(client, channel)).String("chatName").Should().Be("New");
    }

    [Fact]
    public async Task A_linked_chat_keeps_getting_alerts_until_another_one_is_linked()
    {
        var (host, _) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        await PressStartAsync(host, 5551, "Ada", CodeIn(channel));

        var renewed = await (await client.PostAsync(
            $"{Channels}/{channel.String("id")}/telegram-link", null)).JsonAsync();

        renewed.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        renewed.String("chatName").Should().Be("Ada");
        renewed.String("telegramLink").Should().StartWith("https://t.me/");
        (await StoredConfigAsync(host, channel)).ChatId.Should().Be(5551);
    }

    [Fact]
    public async Task A_test_alert_goes_to_the_linked_chat()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        await PressStartAsync(host, 5551, "Ada", CodeIn(channel));

        var result = await (await client.PostAsync($"{Channels}/{channel.String("id")}/test", null)).JsonAsync();

        result.GetProperty("success").GetBoolean().Should().BeTrue();
        var (chatId, text) = telegram.Sent.Last();
        chatId.Should().Be(5551);
        text.Should().StartWith("Test alert: this channel works\n");
    }

    [Fact]
    public async Task A_test_before_the_chat_is_linked_says_what_to_do_and_sends_nothing()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);

        var result = await (await client.PostAsync($"{Channels}/{channel.String("id")}/test", null)).JsonAsync();

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Contain("isn't connected to a Telegram chat");
        telegram.Sent.Should().BeEmpty();
        (await GetAsync(client, channel)).GetProperty("isVerified").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_send_to_the_chat_says_why()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        await PressStartAsync(host, 5551, "Ada", CodeIn(channel));
        telegram.Failure = "Telegram won't let the bot write to this chat.";

        var result = await (await client.PostAsync($"{Channels}/{channel.String("id")}/test", null)).JsonAsync();

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Be("Telegram won't let the bot write to this chat.");
    }

    [Fact]
    public async Task A_telegram_channel_cannot_be_tried_before_it_is_added()
    {
        var (host, telegram) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();

        var result = await (await ClientOn(host, user).PostAsJsonAsync($"{Channels}/test", new { type = "telegram" }))
            .JsonAsync();

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Contain("Add the channel first");
        telegram.Sent.Should().BeEmpty();
    }

    [Fact]
    public async Task Editing_the_reminders_keeps_the_chat()
    {
        var (host, _) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync();
        var client = ClientOn(host, user);
        var channel = await CreateAsync(client);
        await PressStartAsync(host, 5551, "Ada", CodeIn(channel));

        var response = await client.PutAsJsonAsync(
            $"{Channels}/{channel.String("id")}", new { type = "telegram", sendReminders = false });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await response.JsonAsync();
        updated.GetProperty("sendReminders").GetBoolean().Should().BeFalse();
        updated.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        updated.String("chatName").Should().Be("Ada");
        (await StoredConfigAsync(host, channel)).ChatId.Should().Be(5551);
    }

    [Fact]
    public async Task A_new_link_is_only_for_telegram_channels_and_only_for_their_owner()
    {
        var (host, _) = WithBot();
        using var _ = host;
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var other = await factory.NewUserAsync(PlanTier.Starter);
        var client = ClientOn(host, user);
        var telegram = await CreateAsync(ClientOn(host, other));
        var webhook = await (await client.PostAsJsonAsync(
            Channels, new { type = "webhook", url = "https://hooks.example.com/x" })).JsonAsync();

        var before = (await StoredConfigAsync(host, telegram)).LinkSecret;

        var onWebhook = await client.PostAsync($"{Channels}/{webhook.String("id")}/telegram-link", null);
        var onOthers = await client.PostAsync($"{Channels}/{telegram.String("id")}/telegram-link", null);

        onWebhook.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        onOthers.StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Nothing was renewed for an account that doesn't own it.
        (await StoredConfigAsync(host, telegram)).LinkSecret.Should().Be(before);
    }

    [Fact]
    public async Task Signing_in_is_required_for_a_new_link()
    {
        var response = await factory.CreateApiClient().PostAsync($"{Channels}/{Guid.NewGuid()}/telegram-link", null);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    private Task<ChannelConfig> StoredConfigAsync(WebApplicationFactory<Program> host, JsonElement channel) =>
        factory.WithDbAsync(async db =>
        {
            var stored = await db.AlertChannels.IgnoreQueryFilters()
                .SingleAsync(c => c.Id == channel.GetProperty("id").GetGuid());

            return host.Services.GetRequiredService<IChannelProtector>().Unprotect(stored.ConfigJson);
        });

    private Task<int> ExpireAsync(WebApplicationFactory<Program> host, JsonElement channel) =>
        factory.WithDbAsync(async db =>
        {
            var stored = await db.AlertChannels.IgnoreQueryFilters()
                .SingleAsync(c => c.Id == channel.GetProperty("id").GetGuid());
            var protector = host.Services.GetRequiredService<IChannelProtector>();
            stored.ConfigJson = protector.Protect(
                protector.Unprotect(stored.ConfigJson) with { LinkExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) });

            return await db.SaveChangesAsync();
        });

    private sealed class FakeTelegram : ITelegramApi
    {
        public ConcurrentQueue<(long ChatId, string Text)> Sent { get; } = new();

        public string? Failure { get; set; }

        public Task SendMessageAsync(long chatId, string text, CancellationToken cancellationToken)
        {
            Sent.Enqueue((chatId, text));
            return Failure is null ? Task.CompletedTask : throw new AlertSendException(Failure);
        }

        public Task<TelegramUpdates> GetUpdatesAsync(long offset, int timeoutSec, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

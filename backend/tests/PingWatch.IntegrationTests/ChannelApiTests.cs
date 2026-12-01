using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Domain;
using PingWatch.Infrastructure;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class ChannelApiTests(ApiFactory factory)
{
    private const string Channels = "/api/v1/channels";
    private const string SlackUrl = "https://hooks.slack.com/services/T000/B000/verysecrettoken";
    private const string ConfirmSubject = "Confirm PingWatch alerts";
    private const string TeamsUrl =
        "https://default0000.1a.environment.api.powerplatform.com:443/powerautomate/automations/direct/workflows/"
        + "0a1b/triggers/manual/paths/invoke?api-version=1&sp=%2Ftriggers%2Fmanual%2Frun&sv=1.0&sig=verysecretsig";

    private static object Email(string address) => new { type = "email", email = address };

    private static object Webhook(string url = "https://example.com/hook-path-1234", string? secret = "s3cret") =>
        new { type = "webhook", url, secret };

    [Fact]
    public async Task Another_address_gets_only_a_confirmation_until_it_agrees()
    {
        var user = await factory.NewUserAsync();
        var address = AuthTestHelpers.NewEmail();

        var channel = await CreateAsync(user, Email(address));

        channel.GetProperty("isVerified").GetBoolean().Should().BeFalse();
        factory.Email.SentTo(address).Should().ContainSingle(m => m.Subject.Contains(ConfirmSubject));

        // A test does not send an alert to someone who hasn't agreed.
        var test = await TestAsync(user, channel);
        test.GetProperty("success").GetBoolean().Should().BeFalse();
        test.String("error").Should().Contain("isn't confirmed");
        factory.Email.SentTo(address).Should().HaveCount(2)
            .And.OnlyContain(m => m.Subject.Contains(ConfirmSubject));

        var stranger = factory.CreateApiClient();
        var verify = await stranger.PostAsJsonAsync($"{Channels}/verify", new { token = Token(address) });

        verify.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetAsync(user, channel)).GetProperty("isVerified").GetBoolean().Should().BeTrue();
        (await TestAsync(user, channel)).GetProperty("success").GetBoolean().Should().BeTrue();
        factory.Email.SentTo(address).Last().Subject.Should().Be("[PingWatch] Test alert: this channel works");
    }

    [Fact]
    public async Task One_address_gets_at_most_three_confirmations_an_hour_whoever_asks()
    {
        var victim = AuthTestHelpers.NewEmail();
        var first = await factory.NewUserAsync();
        var channel = await CreateAsync(first, Email(victim));

        var errors = new List<string?>();
        for (var i = 0; i < 4; i++)
        {
            errors.Add((await TestAsync(first, channel)).String("error"));
        }

        // A second account, and a different spelling of the address, don't get a fresh allowance.
        var second = await factory.NewUserAsync();
        await CreateAsync(second, Email(victim.ToUpperInvariant()));

        factory.Email.SentTo(victim).Should().HaveCount(3);
        errors.Take(2).Should().OnlyContain(e => e!.Contains("sent the confirmation email again"));
        errors.Skip(2).Should().OnlyContain(e => e!.Contains("Try again in an hour"));
    }

    [Fact]
    public void One_account_can_cause_at_most_ten_confirmations_an_hour()
    {
        // A fresh throttle, so other tests' emails don't count.
        using var services = new ServiceCollection().AddAccountServices().BuildServiceProvider();
        var throttle = services.GetRequiredService<IConfirmationThrottle>();
        var account = Guid.NewGuid();

        var sent = Enumerable.Range(0, 25)
            .Count(i => throttle.TryAcquire(account, $"stranger{i}@example.com"));

        sent.Should().Be(10);
        throttle.TryAcquire(Guid.NewGuid(), "another@example.com").Should().BeTrue();
    }

    [Fact]
    public async Task The_confirmation_email_holds_nothing_the_sender_typed()
    {
        var client = factory.CreateApiClient();
        var owner = AuthTestHelpers.NewEmail();
        await client.SignUpAsync(factory, owner, accountName: "Buy cheap pills at evil.test");
        var address = AuthTestHelpers.NewEmail();

        (await client.PostAsJsonAsync(Channels, Email(address))).StatusCode.Should().Be(HttpStatusCode.Created);

        var message = factory.Email.SentTo(address).Single();
        (message.Subject + message.TextBody).Should().NotContain("evil.test").And.NotContain(owner);
    }

    [Fact]
    public async Task The_users_own_address_needs_no_confirmation()
    {
        var client = factory.CreateApiClient();
        var owner = AuthTestHelpers.NewEmail();
        await client.SignUpAsync(factory, owner);
        var before = factory.Email.SentTo(owner).Count;

        var response = await client.PostAsJsonAsync(Channels, Email(owner.ToUpperInvariant()));

        (await response.JsonAsync()).GetProperty("isVerified").GetBoolean().Should().BeTrue();
        factory.Email.SentTo(owner).Should().HaveCount(before);
    }

    [Fact]
    public async Task Another_accounts_user_still_has_to_confirm()
    {
        var someoneElse = AuthTestHelpers.NewEmail();
        await factory.CreateApiClient().SignUpAsync(factory, someoneElse);
        var user = await factory.NewUserAsync();

        var channel = await CreateAsync(user, Email(someoneElse));

        channel.GetProperty("isVerified").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_link_stops_working_once_the_address_changes()
    {
        var user = await factory.NewUserAsync();
        var first = AuthTestHelpers.NewEmail();
        var second = AuthTestHelpers.NewEmail();
        var channel = await CreateAsync(user, Email(first));
        var oldToken = Token(first);

        var update = await user.Client.PutAsJsonAsync(Url(channel), new { email = second });
        update.StatusCode.Should().Be(HttpStatusCode.OK);

        var anonymous = factory.CreateApiClient();
        (await anonymous.PostAsJsonAsync($"{Channels}/verify", new { token = oldToken }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await GetAsync(user, channel)).GetProperty("isVerified").GetBoolean().Should().BeFalse();
        (await anonymous.PostAsJsonAsync($"{Channels}/verify", new { token = Token(second) }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("")]
    [InlineData(null)]
    public async Task A_bad_confirmation_token_is_refused(string? token)
    {
        var response = await factory.CreateApiClient().PostAsJsonAsync($"{Channels}/verify", new { token });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("webhook", "https://example.com/hook")]
    [InlineData("slack", SlackUrl)]
    [InlineData("discord", "https://discord.com/api/webhooks/1/token")]
    [InlineData("teams", TeamsUrl)]
    public async Task The_free_plan_has_email_only(string type, string url)
    {
        var user = await factory.NewUserAsync();

        var response = await user.Client.PostAsJsonAsync(Channels, new { type, url });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.JsonAsync()).String("code").Should().Be("plan_limit");
    }

    [Fact]
    public async Task Urls_and_secrets_are_encrypted_and_never_returned_in_full()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);

        var slack = await CreateAsync(user, new { type = "slack", url = SlackUrl });
        var webhook = await CreateAsync(user, Webhook());

        slack.String("url").Should().Be("https://hooks.slack.com/…oken");
        webhook.String("url").Should().Be("https://example.com/…1234");
        webhook.GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        var listed = await (await user.Client.GetAsync(Channels)).Content.ReadAsStringAsync();
        listed.Should().NotContain("verysecrettoken").And.NotContain("s3cret").And.NotContain("hook-path");

        var stored = await factory.WithDbAsync(db => db.AlertChannels.IgnoreQueryFilters()
            .Where(c => c.AccountId == user.AccountId).Select(c => c.ConfigJson).ToListAsync());
        stored.Should().HaveCount(2).And.OnlyContain(text =>
            !text.Contains("slack") && !text.Contains("example.com") && !text.Contains("s3cret"));
    }

    [Theory]
    [InlineData(PlanTier.Starter, HttpStatusCode.Forbidden)]
    [InlineData(PlanTier.Pro, HttpStatusCode.Created)]
    public async Task Only_pro_can_add_teams(PlanTier plan, HttpStatusCode expected)
    {
        var user = await factory.NewUserAsync(plan);

        var response = await user.Client.PostAsJsonAsync(Channels, new { type = "teams", url = TeamsUrl });

        response.StatusCode.Should().Be(expected);
    }

    [Fact]
    public async Task A_teams_url_is_stored_encrypted_and_never_returned_in_full()
    {
        var user = await factory.NewUserAsync(PlanTier.Pro);

        var channel = await CreateAsync(user, new { type = "teams", url = TeamsUrl });

        channel.String("type").Should().Be("teams");
        channel.String("url").Should().Be("https://default0000.1a.environment.api.powerplatform.com/…tsig");
        (await ConfigAsync(channel)).Should().Be(new ChannelConfig(Url: TeamsUrl));
        var listed = await (await user.Client.GetAsync(Channels)).Content.ReadAsStringAsync();
        listed.Should().NotContain("verysecretsig");
        var stored = await factory.WithDbAsync(db => db.AlertChannels.IgnoreQueryFilters()
            .Where(c => c.AccountId == user.AccountId).Select(c => c.ConfigJson).SingleAsync());
        stored.Should().NotContain("powerplatform").And.NotContain("verysecretsig");
        (await user.Client.GetJsonAsync("/api/v1/account/usage")).Array("alertChannels")
            .Select(t => t.GetString()).Should().Contain("teams");
    }

    [Fact]
    public async Task An_update_keeps_what_it_leaves_out()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var channel = await CreateAsync(user, Webhook());

        var kept = await UpdateAsync(user, channel, new { sendReminders = false });

        kept.GetProperty("sendReminders").GetBoolean().Should().BeFalse();
        kept.GetProperty("hasSecret").GetBoolean().Should().BeTrue();
        kept.String("url").Should().Be("https://example.com/…1234");
        (await ConfigAsync(channel)).Should().Be(
            new ChannelConfig(Url: "https://example.com/hook-path-1234", Secret: "s3cret"));

        var removed = await UpdateAsync(user, channel, new { secret = "" });

        removed.GetProperty("hasSecret").GetBoolean().Should().BeFalse();
        removed.GetProperty("sendReminders").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_channels_type_cannot_change_and_bad_values_are_refused()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var channel = await CreateAsync(user, Webhook());

        var retyped = await user.Client.PutAsJsonAsync(Url(channel), new { type = "slack", url = SlackUrl });
        var badUrl = await user.Client.PutAsJsonAsync(Url(channel), new { url = "ftp://example.com" });
        var badCreate = await user.Client.PostAsJsonAsync(Channels, new { type = "telegram" });

        foreach (var response in new[] { retyped, badUrl, badCreate })
        {
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        (await ConfigAsync(channel)).Url.Should().Be("https://example.com/hook-path-1234");
    }

    [Fact]
    public async Task A_test_reports_why_a_url_could_not_be_used()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        // The real SSRF guard: an internal address is saved but never contacted.
        var channel = await CreateAsync(user, Webhook("http://127.0.0.1:9/internal"));

        var test = await TestAsync(user, channel);

        test.GetProperty("success").GetBoolean().Should().BeFalse();
        test.String("error").Should().Be("The host could not be resolved to a public address.");
        (await GetAsync(user, channel)).GetProperty("isVerified").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task One_account_cannot_see_or_touch_anothers_channels()
    {
        var owner = await factory.NewUserAsync(PlanTier.Starter);
        var intruder = await factory.NewUserAsync(PlanTier.Starter);
        var channel = await CreateAsync(owner, Webhook());

        (await intruder.Client.GetJsonAsync(Channels)).GetArrayLength().Should().Be(0);
        HttpResponseMessage[] responses =
        [
            await intruder.Client.GetAsync(Url(channel)),
            await intruder.Client.PutAsJsonAsync(Url(channel), new { url = "https://evil.test/" }),
            await intruder.Client.PostAsync($"{Url(channel)}/test", null),
            await intruder.Client.DeleteAsync(Url(channel)),
        ];

        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.NotFound);
        (await ConfigAsync(channel)).Url.Should().Be("https://example.com/hook-path-1234");
    }

    [Fact]
    public async Task Channels_need_a_signed_in_user()
    {
        var anonymous = factory.CreateApiClient();

        (await anonymous.GetAsync(Channels)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Channels, Email("a@example.com")))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Requests_that_send_messages_are_limited_per_account()
    {
        var user = await factory.NewUserAsync();
        var channel = await CreateAsync(user, Email(AuthTestHelpers.NewEmail()));

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 12; i++)
        {
            statuses.Add((await user.Client.PostAsync($"{Url(channel)}/test", null)).StatusCode);
        }

        // Ten a minute, and creating the channel used one.
        statuses.Take(9).Should().OnlyContain(s => s == HttpStatusCode.OK);
        statuses.Skip(9).Should().OnlyContain(s => s == HttpStatusCode.TooManyRequests);
        // Another account has its own allowance, and reading isn't limited.
        var other = await factory.NewUserAsync();
        await CreateAsync(other, Email(AuthTestHelpers.NewEmail()));
        (await user.Client.GetAsync(Url(channel))).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task An_account_has_at_most_twenty_channels()
    {
        var user = await factory.NewUserAsync();
        var protector = factory.Services.GetRequiredService<IChannelProtector>();
        await factory.SeedAsync([.. Enumerable.Range(0, 20).Select(i => new AlertChannel
        {
            AccountId = user.AccountId,
            Type = AlertChannelType.Email,
            ConfigJson = protector.Protect(new ChannelConfig(Email: $"a{i}@example.com")),
        })]);
        var address = AuthTestHelpers.NewEmail();

        var response = await user.Client.PostAsJsonAsync(Channels, Email(address));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        factory.Email.SentTo(address).Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_accounts_first_monitor_alerts_the_owner_by_email()
    {
        var client = factory.CreateApiClient();
        var owner = AuthTestHelpers.NewEmail();
        await client.SignUpAsync(factory, owner);
        var accountId = (await client.GetJsonAsync("/api/v1/account")).GetProperty("id").GetGuid();
        var user = new TestUser(client, accountId);

        var first = await user.CreateMonitorAsync();
        var second = await user.CreateMonitorAsync();

        var channel = (await client.GetJsonAsync(Channels)).EnumerateArray().Single();
        channel.String("type").Should().Be("email");
        channel.String("email").Should().Be(owner);
        channel.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        channel.GetProperty("sendReminders").GetBoolean().Should().BeTrue();
        foreach (var monitor in new[] { first, second })
        {
            (await LinkedAsync(user, monitor)).Should().Equal(channel.GetProperty("id").GetGuid());
        }

        var listed = (await client.GetJsonAsync("/api/v1/monitors")).EnumerateArray().ToList();
        listed.Should().HaveCount(2).And.OnlyContain(m => m.GetProperty("channelIds").GetArrayLength() == 1);
    }

    [Fact]
    public async Task A_monitors_channels_can_be_chosen_kept_replaced_and_cleared()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var a = Id(await CreateAsync(user, Webhook("https://example.com/a")));
        var b = Id(await CreateAsync(user, Webhook("https://example.com/b")));

        var monitor = await user.CreateMonitorAsync(Monitor(a, a));

        (await LinkedAsync(user, monitor)).Should().Equal(a);
        await PutMonitorAsync(user, monitor, new { name = "x", type = "http", url = "https://example.com" });
        (await LinkedAsync(user, monitor)).Should().Equal(new[] { a }, "leaving them out keeps them");
        await PutMonitorAsync(user, monitor, Monitor(b));
        (await LinkedAsync(user, monitor)).Should().Equal(b);
        await PutMonitorAsync(user, monitor, Monitor(a, b));
        (await LinkedAsync(user, monitor)).Should().BeEquivalentTo([a, b]);
        await PutMonitorAsync(user, monitor, Monitor());
        (await LinkedAsync(user, monitor)).Should().BeEmpty();
    }

    [Fact]
    public async Task An_empty_list_means_no_alerts_and_creates_no_channel()
    {
        var user = await factory.NewUserAsync();

        var monitor = await user.CreateMonitorAsync(Monitor());

        (await LinkedAsync(user, monitor)).Should().BeEmpty();
        (await user.Client.GetJsonAsync(Channels)).GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_monitor_cannot_use_another_accounts_channel_or_one_that_does_not_exist()
    {
        var owner = await factory.NewUserAsync(PlanTier.Starter);
        var intruder = await factory.NewUserAsync(PlanTier.Starter);
        var theirs = Id(await CreateAsync(owner, Webhook()));
        var mine = await intruder.CreateMonitorAsync(Monitor());

        foreach (var channel in new[] { theirs, Guid.NewGuid() })
        {
            var create = await intruder.Client.PostAsJsonAsync("/api/v1/monitors", Monitor(channel));
            var update = await intruder.Client.PutAsJsonAsync($"/api/v1/monitors/{mine}", Monitor(channel));

            create.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            update.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        (await LinkedAsync(intruder, mine)).Should().BeEmpty();
        (await intruder.Client.GetJsonAsync("/api/v1/monitors")).GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Deleting_a_channel_removes_it_from_its_monitors()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var channel = await CreateAsync(user, Webhook());
        var monitor = await user.CreateMonitorAsync(Monitor(Id(channel)));

        (await user.Client.DeleteAsync(Url(channel))).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await LinkedAsync(user, monitor)).Should().BeEmpty();
        (await user.Client.GetAsync(Url(channel))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    private static object Monitor(params Guid[] channelIds) =>
        new { name = "Site", type = "http", url = "https://example.com", channelIds };

    private static Guid Id(JsonElement channel) => channel.GetProperty("id").GetGuid();

    private static string Url(JsonElement channel) => $"{Channels}/{Id(channel)}";

    private static async Task<JsonElement> CreateAsync(TestUser user, object body)
    {
        var response = await user.Client.PostAsJsonAsync(Channels, body);
        var json = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(HttpStatusCode.Created, json);

        return JsonDocument.Parse(json).RootElement;
    }

    private static Task<JsonElement> GetAsync(TestUser user, JsonElement channel) =>
        user.Client.GetJsonAsync(Url(channel));

    private static async Task<JsonElement> UpdateAsync(TestUser user, JsonElement channel, object body)
    {
        var response = await user.Client.PutAsJsonAsync(Url(channel), body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        return await response.JsonAsync();
    }

    private static async Task<JsonElement> TestAsync(TestUser user, JsonElement channel)
    {
        var response = await user.Client.PostAsync($"{Url(channel)}/test", null);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        return await response.JsonAsync();
    }

    private static async Task PutMonitorAsync(TestUser user, Guid monitor, object body)
    {
        var response = await user.Client.PutAsJsonAsync($"/api/v1/monitors/{monitor}", body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    private static async Task<List<Guid>> LinkedAsync(TestUser user, Guid monitor) =>
        [.. (await user.Client.GetJsonAsync($"/api/v1/monitors/{monitor}"))
            .Array("channelIds").Select(id => id.GetGuid())];

    private async Task<ChannelConfig> ConfigAsync(JsonElement channel)
    {
        var id = Id(channel);
        var stored = await factory.WithDbAsync(db => db.AlertChannels.IgnoreQueryFilters()
            .Where(c => c.Id == id).Select(c => c.ConfigJson).SingleAsync());

        return factory.Services.GetRequiredService<IChannelProtector>().Unprotect(stored);
    }

    private string Token(string address) =>
        factory.LinkQuery(address, ConfirmSubject)["token"].ToString();
}

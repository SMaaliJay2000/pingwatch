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
public class ChannelTestBeforeSaveApiTests(ApiFactory factory)
{
    private const string TestUrl = "/api/v1/channels/test";
    private const string TestSubject = "[PingWatch] Test alert: this channel works";

    /// <summary>A signed-in account, and its owner's confirmed address.</summary>
    private async Task<(TestUser User, string Address)> NewOwnerAsync()
    {
        var client = factory.CreateApiClient();
        var address = AuthTestHelpers.NewEmail();
        await client.SignUpAsync(factory, address);
        var accountId = (await client.GetJsonAsync("/api/v1/account")).GetProperty("id").GetGuid();

        return (new TestUser(client, accountId), address);
    }

    private static async Task<JsonElement> TryAsync(HttpClient client, object body)
    {
        var response = await client.PostAsJsonAsync(TestUrl, body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());

        return await response.JsonAsync();
    }

    private Task<int> SavedChannelsAsync(TestUser user) =>
        factory.WithDbAsync(db => db.AlertChannels.IgnoreQueryFilters()
            .CountAsync(c => c.AccountId == user.AccountId));

    private int TestEmailsTo(string address) =>
        factory.Email.SentTo(address).Count(m => m.Subject == TestSubject);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_owners_address_gets_a_sample_alert_and_nothing_is_saved(bool typedDifferently)
    {
        var (user, address) = await NewOwnerAsync();
        var typed = typedDifferently ? $"  {address.ToUpperInvariant()} " : address;

        var result = await TryAsync(user.Client, new { type = "email", email = typed });

        result.GetProperty("success").GetBoolean().Should().BeTrue();
        TestEmailsTo(address).Should().Be(1);
        (await SavedChannelsAsync(user)).Should().Be(0);
    }

    [Fact]
    public async Task Another_address_gets_no_email_at_all_before_it_is_added()
    {
        var (user, _) = await NewOwnerAsync();
        var stranger = AuthTestHelpers.NewEmail();

        var result = await TryAsync(user.Client, new { type = "email", email = stranger });

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Be(ChannelService.UnprovenAddressMessage);
        // Not even the request to agree: that comes with adding the channel.
        factory.Email.SentTo(stranger).Should().BeEmpty();
        (await SavedChannelsAsync(user)).Should().Be(0);
    }

    [Fact]
    public async Task An_address_another_account_has_confirmed_is_not_enough()
    {
        var (_, theirs) = await NewOwnerAsync();
        var (intruder, _) = await NewOwnerAsync();

        var result = await TryAsync(intruder.Client, new { type = "email", email = theirs });

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        TestEmailsTo(theirs).Should().Be(0);
    }

    [Theory]
    [InlineData("webhook", "https://hooks.example.com/x")]
    [InlineData("slack", "https://hooks.slack.com/services/T0/B0/x")]
    [InlineData("teams", "https://x.environment.api.powerplatform.com/workflows/1?sig=a")]
    public async Task A_type_the_plan_lacks_is_refused_and_nothing_is_sent(string type, string url)
    {
        var sender = new RecordingSender(Enum.Parse<AlertChannelType>(type, ignoreCase: true));
        var user = await factory.NewUserAsync();
        using var host = HostWith(sender);

        var response = await ClientOn(host, user).PostAsJsonAsync(TestUrl, new { type, url });

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await response.JsonAsync()).String("code").Should().Be("plan_limit");
        sender.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("webhook", "ftp://example.com/hook")]
    [InlineData("slack", "https://example.com/not-slack")]
    [InlineData("teams", "https://contoso.webhook.office.com/webhookb2/old")]
    [InlineData("webhook", null)]
    public async Task A_value_that_could_not_be_saved_cannot_be_tested(string type, string? url)
    {
        var sender = new RecordingSender(Enum.Parse<AlertChannelType>(type, ignoreCase: true));
        var user = await factory.NewUserAsync(PlanTier.Pro);
        using var host = HostWith(sender);

        var response = await ClientOn(host, user).PostAsJsonAsync(TestUrl, new { type, url });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        sender.Sent.Should().BeEmpty();
    }

    [Theory]
    [InlineData("telegram")]
    [InlineData(null)]
    public async Task A_type_that_is_not_available_is_refused(string? type)
    {
        var user = await factory.NewUserAsync(PlanTier.Pro);

        var response = await user.Client.PostAsJsonAsync(TestUrl, new { type, url = "https://example.com" });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_sample_goes_where_the_values_say_and_nothing_is_saved()
    {
        var sender = new RecordingSender(AlertChannelType.Webhook);
        var user = await factory.NewUserAsync(PlanTier.Starter);
        (await user.Client.PutAsJsonAsync(
            "/api/v1/account", new { name = "Zoned", timeZone = "Asia/Colombo" })).EnsureSuccessStatusCode();
        using var host = HostWith(sender);

        var result = await TryAsync(
            ClientOn(host, user), new { type = "webhook", url = " https://hooks.example.com/x ", secret = "s3cret" });

        result.GetProperty("success").GetBoolean().Should().BeTrue();
        result.GetProperty("error").ValueKind.Should().Be(JsonValueKind.Null);
        var (config, message) = sender.Sent.Should().ContainSingle().Subject;
        config.Should().Be(new ChannelConfig(Url: "https://hooks.example.com/x", Secret: "s3cret"));
        message.Event.Should().Be(AlertEvent.Test);
        message.TimeZone.Should().Be("Asia/Colombo");
        (await SavedChannelsAsync(user)).Should().Be(0);
    }

    [Fact]
    public async Task A_failed_send_says_why()
    {
        var sender = new RecordingSender(AlertChannelType.Webhook, failure: "The endpoint answered HTTP 404.");
        var user = await factory.NewUserAsync(PlanTier.Starter);
        using var host = HostWith(sender);

        var result = await TryAsync(
            ClientOn(host, user), new { type = "webhook", url = "https://hooks.example.com/x" });

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Be("The endpoint answered HTTP 404.");
    }

    [Fact]
    public async Task An_internal_address_is_never_contacted()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);

        // The real sender and SSRF guard.
        var result = await TryAsync(user.Client, new { type = "webhook", url = "http://127.0.0.1:9/internal" });

        result.GetProperty("success").GetBoolean().Should().BeFalse();
        result.String("error").Should().Be("The host could not be resolved to a public address.");
    }

    [Fact]
    public async Task Signing_in_is_required()
    {
        var response = await factory.CreateApiClient()
            .PostAsJsonAsync(TestUrl, new { type = "email", email = "someone@example.com" });

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tests_before_saving_share_the_limit_on_sending()
    {
        var user = await factory.NewUserAsync();
        var body = new { type = "email", email = AuthTestHelpers.NewEmail() };

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 11; i++)
        {
            statuses.Add((await user.Client.PostAsJsonAsync(TestUrl, body)).StatusCode);
        }

        statuses.Take(10).Should().OnlyContain(s => s == HttpStatusCode.OK);
        statuses[10].Should().Be(HttpStatusCode.TooManyRequests);
        // Adding a channel draws on the same ten a minute.
        (await user.Client.PostAsJsonAsync("/api/v1/channels", body))
            .StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    /// <summary>The same API, with the sender of one type replaced by one that only records.</summary>
    private WebApplicationFactory<Program> HostWith(RecordingSender sender) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IAlertSender>();
            services.AddSingleton<IAlertSender>(sender);
        }));

    private static HttpClient ClientOn(WebApplicationFactory<Program> host, TestUser user)
    {
        var client = host.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });
        client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;

        return client;
    }

    private sealed class RecordingSender(AlertChannelType type, string? failure = null) : IAlertSender
    {
        public ConcurrentQueue<(ChannelConfig Config, AlertMessage Message)> Sent { get; } = new();

        public AlertChannelType Type => type;

        public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken)
        {
            Sent.Enqueue((config, message));
            return failure is null ? Task.CompletedTask : throw new AlertSendException(failure);
        }
    }
}

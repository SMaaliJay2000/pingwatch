using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class BillingDowngradeTests(ApiFactory factory)
{
    private async Task<List<Guid>> CreateMonitorsAsync(TestUser user, int count)
    {
        var ids = new List<Guid>();
        for (var i = 1; i <= count; i++)
        {
            ids.Add(await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor($"Monitor {i}")));
        }

        return ids;
    }

    private Task<List<(Guid Id, MonitorStatus Status)>> StatusesAsync(TestUser user) =>
        factory.WithDbAsync(async db => (await db.Monitors.IgnoreQueryFilters()
                .Where(m => m.AccountId == user.AccountId)
                .OrderBy(m => m.CreatedAt).ThenBy(m => m.Id)
                .ToListAsync())
            .Select(m => (m.Id, m.Status))
            .ToList());

    private static async Task<Guid> CreateChannelAsync(TestUser user, object body)
    {
        var response = await user.Client.PostAsJsonAsync("/api/v1/channels", body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.JsonAsync()).GetProperty("id").GetGuid();
    }

    private static async Task<List<Guid>> ChannelsOfAsync(TestUser user, Guid monitorId) =>
        [.. (await user.Client.GetJsonAsync($"/api/v1/monitors/{monitorId}"))
            .Array("channelIds").Select(c => c.GetGuid())];

    [Fact]
    public async Task Monitors_over_the_new_limit_are_paused_and_the_oldest_stay_active()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        var ids = await CreateMonitorsAsync(user, 8);
        // Already paused, so it doesn't use up one of the five places.
        (await user.Client.PostAsync($"/api/v1/monitors/{ids[1]}/pause", null)).EnsureSuccessStatusCode();
        var incidents = new[] { ids[0], ids[7] }
            .Select(id => new Incident
            {
                AccountId = user.AccountId,
                MonitorId = id,
                StartedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
                Cause = "HTTP 503",
            })
            .ToArray();
        await factory.SeedAsync([.. incidents]);

        await factory.ShouldAcceptAsync(subscription.Event(2, "canceled"));

        var statuses = await StatusesAsync(user);
        statuses.Should().HaveCount(8, "monitors are paused, never deleted");
        statuses.Select(s => s.Status == MonitorStatus.Paused)
            .Should().Equal(false, true, false, false, false, false, true, true);

        var stored = await factory.WithDbAsync(db => db.Incidents.IgnoreQueryFilters()
            .Where(i => i.AccountId == user.AccountId)
            .ToListAsync());
        stored.Single(i => i.MonitorId == ids[7]).ResolvedAt.Should().NotBeNull();
        stored.Single(i => i.MonitorId == ids[0]).ResolvedAt.Should().BeNull("that monitor is still checked");

        // The new limits hold afterwards.
        var create = await user.Client.PostAsJsonAsync("/api/v1/monitors", MonitorTestHelpers.HttpMonitor());
        create.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var resume = await user.Client.PostAsync($"/api/v1/monitors/{ids[7]}/resume", null);
        resume.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_smaller_paid_plan_that_still_fits_pauses_nothing()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        await CreateMonitorsAsync(user, 7);

        await factory.ShouldAcceptAsync(subscription.Event(2, price: FakePaddle.StarterMonthly));

        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Starter);
        (await StatusesAsync(user)).Should().NotContain(s => s.Status == MonitorStatus.Paused);
    }

    [Fact]
    public async Task A_monitor_that_would_go_quiet_gets_the_owners_email()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        var webhook = await CreateChannelAsync(
            user, new { type = "webhook", url = "https://hooks.example.com/pingwatch" });
        var webhookOnly = await user.CreateMonitorAsync(new
        {
            name = "Webhook only", type = "http", url = "https://example.com", channelIds = new[] { webhook },
        });
        var silentByChoice = await user.CreateMonitorAsync(new
        {
            name = "No alerts", type = "http", url = "https://example.com", channelIds = Array.Empty<Guid>(),
        });
        // The account's own email channel was never needed until now.
        (await user.Client.GetJsonAsync("/api/v1/channels")).GetArrayLength().Should().Be(1);

        await factory.ShouldAcceptAsync(subscription.Event(2, "canceled"));

        var channels = (await user.Client.GetJsonAsync("/api/v1/channels")).EnumerateArray().ToList();
        var email = channels.Single(c => c.String("type") == "email");
        email.GetProperty("isVerified").GetBoolean().Should().BeTrue();
        email.String("email").Should().Contain("@example.com");
        (await ChannelsOfAsync(user, webhookOnly))
            .Should().BeEquivalentTo([webhook, email.GetProperty("id").GetGuid()]);
        (await ChannelsOfAsync(user, silentByChoice)).Should().BeEmpty();
    }

    [Fact]
    public async Task Moving_from_pro_to_starter_gives_a_teams_only_monitor_the_owners_email()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        var teams = await CreateChannelAsync(user, new
        {
            type = "teams", url = "https://x.environment.api.powerplatform.com/workflows/1?sig=a",
        });
        var teamsOnly = await user.CreateMonitorAsync(new
        {
            name = "Teams only", type = "http", url = "https://example.com", channelIds = new[] { teams },
        });

        await factory.ShouldAcceptAsync(subscription.Event(2, price: FakePaddle.StarterMonthly));

        var channels = (await user.Client.GetJsonAsync("/api/v1/channels")).EnumerateArray().ToList();
        var email = channels.Single(c => c.String("type") == "email").GetProperty("id").GetGuid();
        (await ChannelsOfAsync(user, teamsOnly)).Should().BeEquivalentTo([teams, email]);
    }

    [Fact]
    public async Task An_existing_owner_email_channel_is_reused_and_covered_monitors_are_left_alone()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        // The first monitor creates the owner's email channel.
        var covered = await user.CreateMonitorAsync();
        var email = (await ChannelsOfAsync(user, covered)).Single();
        var webhook = await CreateChannelAsync(
            user, new { type = "webhook", url = "https://hooks.example.com/pingwatch" });
        var webhookOnly = await user.CreateMonitorAsync(new
        {
            name = "Webhook only", type = "http", url = "https://example.com", channelIds = new[] { webhook },
        });

        await factory.ShouldAcceptAsync(subscription.Event(2, "canceled"));

        (await user.Client.GetJsonAsync("/api/v1/channels")).GetArrayLength().Should().Be(2);
        (await ChannelsOfAsync(user, webhookOnly)).Should().BeEquivalentTo([webhook, email]);
        (await ChannelsOfAsync(user, covered)).Should().Equal(email);
    }

    [Fact]
    public async Task A_downgrade_touches_only_its_own_account()
    {
        var bystander = await factory.NewUserAsync(PlanTier.Pro);
        await CreateMonitorsAsync(bystander, 7);
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        await CreateMonitorsAsync(user, 6);

        await factory.ShouldAcceptAsync(subscription.Event(2, "canceled"));

        (await StatusesAsync(user)).Count(s => s.Status == MonitorStatus.Paused).Should().Be(1);
        (await StatusesAsync(bystander)).Should().NotContain(s => s.Status == MonitorStatus.Paused);
        (await factory.AccountAsync(bystander.AccountId)).Plan.Should().Be(PlanTier.Pro);
    }

    [Fact]
    public async Task A_monitor_created_during_a_downgrade_is_held_to_the_new_limit()
    {
        var user = await factory.NewUserAsync(PlanTier.Pro);
        await CreateMonitorsAsync(user, 5);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingWatchDbContext>();
        Task<HttpResponseMessage> create;

        // Plays the webhook: takes the account lock, then changes the plan.
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM accounts WHERE id = {user.AccountId} FOR NO KEY UPDATE");
            create = user.Client.PostAsJsonAsync("/api/v1/monitors", MonitorTestHelpers.HttpMonitor());
            // Long enough for the request to reach the lock and wait there.
            await Task.Delay(TimeSpan.FromSeconds(2));
            await db.Database.ExecuteSqlAsync($"UPDATE accounts SET plan = 'free' WHERE id = {user.AccountId}");
            await transaction.CommitAsync();
        }

        (await create).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await StatusesAsync(user)).Should().HaveCount(5);
    }
}

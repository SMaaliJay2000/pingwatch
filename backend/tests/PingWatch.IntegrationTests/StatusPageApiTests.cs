using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class StatusPageApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/status-pages";

    private static string NewSlug() => $"page-{Guid.NewGuid():N}";

    private static object Page(string slug, object[]? monitors = null, bool? isPublic = null, string title = "Acme") =>
        new { slug, title, isPublic, monitors };

    private static object Item(Guid monitorId, string? displayName = null) => new { monitorId, displayName };

    private static async Task<JsonElement> CreateAsync(TestUser user, object body)
    {
        var response = await user.Client.PostAsJsonAsync(Url, body);
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return await response.JsonAsync();
    }

    private static List<(Guid, string?)> Monitors(JsonElement page) =>
        [.. page.Array("monitors").Select(m => (m.GetProperty("monitorId").GetGuid(), m.String("displayName")))];

    private static async Task ShouldRejectAsync(HttpResponseMessage response, string field)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.JsonAsync()).GetProperty("errors").TryGetProperty(field, out _).Should().BeTrue();
    }

    [Fact]
    public async Task A_page_can_be_created_reordered_and_deleted()
    {
        var user = await factory.NewUserAsync();
        var first = await user.CreateMonitorAsync();
        var second = await user.CreateMonitorAsync();
        var slug = NewSlug();

        var created = await CreateAsync(user, new
        {
            slug = $"  {slug.ToUpperInvariant()} ",
            title = " Acme ",
            logoUrl = "",
            monitors = new[] { Item(second, "  Website "), Item(first, "   ") },
        });

        created.String("slug").Should().Be(slug);
        created.String("title").Should().Be("Acme");
        created.IsNull("logoUrl").Should().BeTrue();
        created.GetProperty("isPublic").GetBoolean().Should().BeTrue();
        Monitors(created).Should().Equal((second, "Website"), (first, null));
        var pageUrl = $"{Url}/{created.GetProperty("id").GetGuid()}";

        var third = await user.CreateMonitorAsync();
        var update = await user.Client.PutAsJsonAsync(
            pageUrl, Page(slug, [Item(first, "API"), Item(third)], isPublic: false));

        update.StatusCode.Should().Be(HttpStatusCode.OK, await update.Content.ReadAsStringAsync());
        Monitors(await user.Client.GetJsonAsync(pageUrl)).Should().Equal((first, "API"), (third, null));
        (await user.Client.GetJsonAsync(Url)).EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("isPublic").GetBoolean().Should().BeFalse();

        (await user.Client.DeleteAsync(pageUrl)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await user.Client.GetAsync(pageUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await user.Client.GetAsync("/api/v1/monitors/" + first)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Leaving_monitors_and_visibility_out_of_an_update_keeps_them()
    {
        var user = await factory.NewUserAsync();
        var monitor = await user.CreateMonitorAsync();
        var slug = NewSlug();
        var created = await CreateAsync(user, Page(slug, [Item(monitor)], isPublic: false));

        var update = await user.Client.PutAsJsonAsync(
            $"{Url}/{created.GetProperty("id").GetGuid()}", new { slug, title = "Renamed" });

        var updated = await update.JsonAsync();
        updated.String("title").Should().Be("Renamed");
        updated.GetProperty("isPublic").GetBoolean().Should().BeFalse("a hidden page must not become public");
        Monitors(updated).Should().Equal((monitor, null));
    }

    [Fact]
    public async Task An_address_in_use_by_another_account_is_taken()
    {
        var owner = await factory.NewUserAsync();
        var slug = NewSlug();
        await CreateAsync(owner, Page(slug));

        var other = await factory.NewUserAsync();
        await ShouldRejectAsync(await other.Client.PostAsJsonAsync(Url, Page(slug.ToUpperInvariant())), "slug");

        // The failed attempt used up nothing, and a rename into the address fails too.
        var own = await CreateAsync(other, Page(NewSlug()));
        var rename = await other.Client.PutAsJsonAsync($"{Url}/{own.GetProperty("id").GetGuid()}", Page(slug));
        await ShouldRejectAsync(rename, "slug");

        // Saving a page under its own address is fine.
        var page = (await owner.Client.GetJsonAsync(Url)).EnumerateArray().Single();
        (await owner.Client.PutAsJsonAsync($"{Url}/{page.GetProperty("id").GetGuid()}", Page(slug)))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task The_plan_limits_how_many_pages_an_account_has()
    {
        var user = await factory.NewUserAsync();
        await CreateAsync(user, Page(NewSlug(), isPublic: false));

        var second = await user.Client.PostAsJsonAsync(Url, Page(NewSlug()));

        second.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await second.JsonAsync();
        problem.String("code").Should().Be("plan_limit");
        problem.String("detail").Should().Be("Your plan allows 1 status page.");

        await factory.SetPlanAsync(user.AccountId, PlanTier.Starter);
        await CreateAsync(user, Page(NewSlug()));
        (await user.Client.GetJsonAsync("/api/v1/account/usage"))
            .GetProperty("statusPages").Int("used").Should().Be(2);
    }

    [Fact]
    public async Task Requests_at_the_same_moment_cannot_pass_the_limit_together()
    {
        var user = await factory.NewUserAsync();

        var responses = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(_ => user.Client.PostAsJsonAsync(Url, Page(NewSlug()))));

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Forbidden).Should().Be(5);
    }

    [Fact]
    public async Task Creating_a_page_waits_for_the_account_lock()
    {
        var user = await factory.NewUserAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingWatchDbContext>();
        Task<HttpResponseMessage> create;

        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT 1 FROM accounts WHERE id = {user.AccountId} FOR NO KEY UPDATE");
            create = user.Client.PostAsJsonAsync(Url, Page(NewSlug()));

            // A request that skipped the lock would finish well within this.
            var first = await Task.WhenAny(create, Task.Delay(TimeSpan.FromSeconds(2)));
            first.Should().NotBeSameAs(create, "the plan limit is only safe if creates take turns");

            await transaction.CommitAsync();
        }

        (await create).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_page_cannot_show_another_accounts_monitor()
    {
        var stranger = await factory.NewUserAsync();
        var theirs = await stranger.CreateMonitorAsync();
        var user = await factory.NewUserAsync();
        var mine = await user.CreateMonitorAsync();

        await ShouldRejectAsync(
            await user.Client.PostAsJsonAsync(Url, Page(NewSlug(), [Item(mine), Item(theirs)])), "monitors");

        var page = await CreateAsync(user, Page(NewSlug(), [Item(mine)]));
        var pageUrl = $"{Url}/{page.GetProperty("id").GetGuid()}";
        await ShouldRejectAsync(
            await user.Client.PutAsJsonAsync(pageUrl, Page(NewSlug(), [Item(theirs)])), "monitors");
        Monitors(await user.Client.GetJsonAsync(pageUrl)).Should().Equal((mine, null));
    }

    [Fact]
    public async Task Another_account_cannot_see_or_change_a_page()
    {
        var owner = await factory.NewUserAsync();
        var page = await CreateAsync(owner, Page(NewSlug()));
        var pageUrl = $"{Url}/{page.GetProperty("id").GetGuid()}";
        var other = await factory.NewUserAsync();

        (await other.Client.GetJsonAsync(Url)).GetArrayLength().Should().Be(0);
        (await other.Client.GetAsync(pageUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Client.PutAsJsonAsync(pageUrl, Page(NewSlug()))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await other.Client.DeleteAsync(pageUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await owner.Client.GetAsync(pageUrl)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Managing_pages_requires_signing_in()
    {
        var anonymous = factory.CreateApiClient();

        (await anonymous.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync(Url, Page(NewSlug()))).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Deleting_a_monitor_takes_it_off_the_page()
    {
        var user = await factory.NewUserAsync();
        var first = await user.CreateMonitorAsync();
        var second = await user.CreateMonitorAsync();
        var page = await CreateAsync(user, Page(NewSlug(), [Item(first), Item(second)]));

        (await user.Client.DeleteAsync("/api/v1/monitors/" + first)).EnsureSuccessStatusCode();

        Monitors(await user.Client.GetJsonAsync($"{Url}/{page.GetProperty("id").GetGuid()}"))
            .Should().Equal((second, null));
        (await factory.WithDbAsync(db => db.StatusPageMonitors.IgnoreQueryFilters()
            .CountAsync(m => m.AccountId == user.AccountId))).Should().Be(1);
    }
}

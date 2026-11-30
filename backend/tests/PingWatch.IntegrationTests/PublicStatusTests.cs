using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

// Each test uses its own address, so the 30 second cache can't leak between tests.
[Collection(ApiCollection.Name)]
public class PublicStatusTests(ApiFactory factory)
{
    private static string NewSlug() => $"public-{Guid.NewGuid():N}";

    private static string PublicUrl(string slug) => $"/api/v1/public/status/{slug}";

    private static async Task<Guid> PublishAsync(
        TestUser user, string slug, bool isPublic = true, params (Guid Id, string? Name)[] monitors)
    {
        var response = await user.Client.PostAsJsonAsync("/api/v1/status-pages", new
        {
            slug,
            title = "Acme status",
            logoUrl = "https://cdn.example.com/logo.png",
            isPublic,
            monitors = monitors.Select(m => new { monitorId = m.Id, displayName = m.Name }),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync());
        return (await response.JsonAsync()).GetProperty("id").GetGuid();
    }

    private Task<JsonElement> VisitAsync(string slug) => factory.CreateApiClient().GetJsonAsync(PublicUrl(slug));

    private static List<decimal?> Days(JsonElement monitor) =>
        [.. monitor.Array("days").Select(d => d.ValueKind == JsonValueKind.Null ? (decimal?)null : d.GetDecimal())];

    private static DateTimeOffset At(int daysAgo) =>
        new DateTimeOffset(DateTime.UtcNow.Date, TimeSpan.Zero).AddDays(-daysAgo);

    private static DailyStat Stat(TestUser user, Guid monitorId, int daysAgo, int checks, int failures) => new()
    {
        AccountId = user.AccountId,
        MonitorId = monitorId,
        Date = DateOnly.FromDateTime(At(daysAgo).UtcDateTime),
        Checks = checks,
        Failures = failures,
    };

    private static Incident NewIncident(
        TestUser user, Guid monitorId, DateTimeOffset startedAt, DateTimeOffset? resolvedAt = null) => new()
        {
            AccountId = user.AccountId,
            MonitorId = monitorId,
            StartedAt = startedAt,
            ResolvedAt = resolvedAt,
            Cause = "Keyword \"internal-marker\" not found.",
        };

    private Task SetStatusAsync(Guid monitorId, MonitorStatus status) =>
        factory.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Id == monitorId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, status)));

    [Fact]
    public async Task Only_a_published_page_can_be_visited()
    {
        var user = await factory.NewUserAsync();
        var hidden = NewSlug();
        await PublishAsync(user, hidden, isPublic: false);
        var visitor = factory.CreateApiClient();

        (await visitor.GetAsync(PublicUrl(hidden))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await visitor.GetAsync(PublicUrl(NewSlug()))).StatusCode.Should().Be(HttpStatusCode.NotFound);
        // Being signed in as the owner doesn't show a hidden page either.
        (await user.Client.GetAsync(PublicUrl(hidden))).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_page_shows_monitors_in_order_with_the_chosen_names()
    {
        var user = await factory.NewUserAsync();
        var first = await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("First"));
        var second = await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("Second"));
        await SetStatusAsync(first, MonitorStatus.Up);
        await SetStatusAsync(second, MonitorStatus.Down);
        var slug = NewSlug();
        await PublishAsync(user, slug, true, (second, "Payments"), (first, null));

        var page = await VisitAsync(slug.ToUpperInvariant());

        page.String("title").Should().Be("Acme status");
        page.String("logoUrl").Should().Be("https://cdn.example.com/logo.png");
        page.String("overall").Should().Be("partial_outage");
        page.Array("monitors").Select(m => (m.String("name"), m.String("status")))
            .Should().Equal(("Payments", "down"), ("First", "up"));
        page.Array("monitors")[0].IsNull("uptime90d").Should().BeTrue();
        Days(page.Array("monitors")[0]).Should().HaveCount(90).And.OnlyContain(d => d == null);
    }

    [Fact]
    public async Task Ninety_days_come_from_daily_totals_and_the_last_two_from_checks()
    {
        var user = await factory.NewUserAsync();
        var monitor = await user.CreateMonitorAsync();
        await factory.SeedAsync(
            Stat(user, monitor, daysAgo: 90, checks: 10, failures: 10),  // too old to show
            Stat(user, monitor, daysAgo: 89, checks: 100, failures: 1),  // the first day shown
            Stat(user, monitor, daysAgo: 2, checks: 100, failures: 0),
            // The rollup may have covered these already. Raw results win, so nothing counts twice.
            Stat(user, monitor, daysAgo: 1, checks: 500, failures: 500),
            Stat(user, monitor, daysAgo: 0, checks: 500, failures: 500),
            user.Result(monitor, At(1), true),
            user.Result(monitor, At(1).AddSeconds(1), false),
            user.Result(monitor, At(0), true),
            // Raw results older than yesterday are left to the daily totals.
            user.Result(monitor, At(2), false));
        var slug = NewSlug();
        await PublishAsync(user, slug, true, (monitor, null));

        var page = await VisitAsync(slug);

        page.String("firstDay").Should().Be(DateOnly.FromDateTime(At(89).UtcDateTime).ToString("yyyy-MM-dd"));
        var shown = page.Array("monitors").Single();
        var days = Days(shown);
        days.Should().HaveCount(90);
        days[0].Should().Be(99m);
        days[87].Should().Be(100m);
        days[88].Should().Be(50m);
        days[89].Should().Be(100m);
        days.Count(d => d is not null).Should().Be(4);
        // 203 checks, 2 failures.
        shown.GetProperty("uptime90d").GetDecimal().Should().Be(99.014m);
    }

    [Fact]
    public async Task Nothing_private_is_published()
    {
        var user = await factory.NewUserAsync();
        var monitor = await user.CreateMonitorAsync(new
        {
            name = "Shop",
            type = "keyword",
            url = "https://secret-host.example.com/health?key=abc123",
            keyword = "internal-marker",
        });
        await factory.SeedAsync(NewIncident(user, monitor, DateTimeOffset.UtcNow.AddHours(-1)));
        var slug = NewSlug();
        var pageId = await PublishAsync(user, slug, true, (monitor, null));

        var body = await factory.CreateApiClient().GetStringAsync(PublicUrl(slug));

        body.Should().Contain("Shop");
        body.Should().NotContainAny(
            "secret-host", "abc123", "internal-marker",
            monitor.ToString(), user.AccountId.ToString(), pageId.ToString());
    }

    [Fact]
    public async Task Only_the_pages_own_monitors_and_account_are_counted()
    {
        var stranger = await factory.NewUserAsync();
        var theirs = await stranger.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("Theirs"));
        var user = await factory.NewUserAsync();
        var shown = await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("Shown"));
        var left = await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("Left out"));
        await factory.SeedAsync(
            stranger.Result(theirs, At(0), false),
            user.Result(left, At(0), false),
            Stat(user, left, daysAgo: 5, checks: 10, failures: 10),
            user.Result(shown, At(0), true),
            NewIncident(stranger, theirs, DateTimeOffset.UtcNow.AddHours(-1)),
            NewIncident(user, left, DateTimeOffset.UtcNow.AddHours(-1)));
        var slug = NewSlug();
        await PublishAsync(user, slug, true, (shown, null));

        var page = await VisitAsync(slug);

        var monitor = page.Array("monitors").Should().ContainSingle().Which;
        monitor.String("name").Should().Be("Shown");
        monitor.GetProperty("uptime90d").GetDecimal().Should().Be(100m);
        page.Array("incidents").Should().BeEmpty();
    }

    [Fact]
    public async Task Incidents_are_recent_with_open_ones_first()
    {
        var user = await factory.NewUserAsync();
        var monitor = await user.CreateMonitorAsync(MonitorTestHelpers.HttpMonitor("Internal name"));
        var now = DateTimeOffset.UtcNow;
        var longRunning = NewIncident(user, monitor, At(120));
        var old = NewIncident(user, monitor, At(100), At(99));
        var many = Enumerable.Range(1, 25)
            .Select(i => NewIncident(user, monitor, now.AddDays(-i), now.AddDays(-i).AddMinutes(5)));
        await factory.SeedAsync([longRunning, old, .. many]);
        var slug = NewSlug();
        await PublishAsync(user, slug, true, (monitor, "Website"));

        var incidents = (await VisitAsync(slug)).Array("incidents");

        incidents.Should().HaveCount(20);
        incidents.Should().OnlyContain(i => i.String("monitorName") == "Website");
        incidents[0].IsNull("resolvedAt").Should().BeTrue("an outage that is still going comes first");
        incidents[1].GetProperty("startedAt").GetDateTimeOffset()
            .Should().BeCloseTo(now.AddDays(-1), TimeSpan.FromSeconds(1));
        incidents.Select(i => i.GetProperty("startedAt").GetDateTimeOffset())
            .Should().OnlyContain(at => at > At(89) || at < At(110));
    }

    [Fact]
    public async Task The_page_is_cached_even_when_a_query_string_is_added()
    {
        var user = await factory.NewUserAsync();
        var slug = NewSlug();
        var pageId = await PublishAsync(user, slug);
        (await VisitAsync(slug)).String("title").Should().Be("Acme status");

        (await user.Client.PutAsJsonAsync($"/api/v1/status-pages/{pageId}", new { slug, title = "Changed" }))
            .EnsureSuccessStatusCode();

        var visitor = factory.CreateApiClient();
        (await visitor.GetJsonAsync(PublicUrl(slug))).String("title").Should().Be("Acme status");
        (await visitor.GetJsonAsync(PublicUrl(slug) + "?skip=cache")).String("title")
            .Should().Be("Acme status");
    }

    [Fact]
    public async Task A_cached_page_can_still_be_read_by_the_web_app()
    {
        var user = await factory.NewUserAsync();
        var slug = NewSlug();
        await PublishAsync(user, slug);
        // Filled by a client that isn't a browser, so the stored response has no CORS headers.
        await VisitAsync(slug);

        var request = new HttpRequestMessage(HttpMethod.Get, PublicUrl(slug));
        request.Headers.Add("Origin", ApiFactory.AppBaseUrl);
        var response = await factory.CreateApiClient().SendAsync(request);

        response.Headers.Contains("Age").Should().BeTrue("this must be the cached copy");
        response.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal(ApiFactory.AppBaseUrl);
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

/// <summary>What the web app needs from the API: cross-origin access and the dashboard's recent checks.</summary>
[Collection(ApiCollection.Name)]
public class WebAppSupportTests(ApiFactory factory)
{
    private const string AllowOrigin = "Access-Control-Allow-Origin";

    [Fact]
    public async Task The_web_app_may_preflight_and_send_its_cookie()
    {
        var response = await SendFromAsync(
            ApiFactory.AppBaseUrl, HttpMethod.Options, "/api/v1/monitors", preflight: true);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent);
        Header(response, AllowOrigin).Should().Be(ApiFactory.AppBaseUrl);
        Header(response, "Access-Control-Allow-Credentials").Should().Be("true");
        Header(response, "Access-Control-Allow-Headers").Should().Contain("authorization");
    }

    [Theory]
    [InlineData("https://evil.test")]
    [InlineData("https://app.test.evil.test")]
    [InlineData("http://app.test")]
    [InlineData("null")]
    public async Task No_other_origin_is_allowed(string origin)
    {
        var preflight = await SendFromAsync(origin, HttpMethod.Options, "/api/v1/auth/refresh", preflight: true);
        var request = await SendFromAsync(origin, HttpMethod.Post, "/api/v1/auth/refresh");

        preflight.Headers.Contains(AllowOrigin).Should().BeFalse();
        request.Headers.Contains(AllowOrigin).Should().BeFalse();
    }

    [Fact]
    public async Task The_web_app_can_read_a_rejected_request()
    {
        var unauthorized = await SendFromAsync(ApiFactory.AppBaseUrl, HttpMethod.Get, "/api/v1/monitors");

        unauthorized.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Header(unauthorized, AllowOrigin).Should().Be(ApiFactory.AppBaseUrl);

        var client = factory.CreateApiClient(ApiFactory.NewIp());
        client.DefaultRequestHeaders.Add("Origin", ApiFactory.AppBaseUrl);
        HttpResponseMessage last = null!;
        for (var i = 0; i < 6; i++)
        {
            last = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = "a@example.com", password = "x" });
        }

        last.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        Header(last, AllowOrigin).Should().Be(ApiFactory.AppBaseUrl);
    }

    [Fact]
    public async Task A_monitor_lists_its_latest_thirty_response_times_oldest_first()
    {
        var user = await factory.NewUserAsync(PlanTier.Starter);
        var busy = await user.CreateMonitorAsync();
        var failing = await user.CreateMonitorAsync();
        var untouched = await user.CreateMonitorAsync();
        var now = DateTimeOffset.UtcNow;
        // 40 checks, a minute apart. Response time tells them apart.
        await factory.SeedAsync(
            [.. Enumerable.Range(1, 40).Select(i => user.Result(busy, now.AddMinutes(i - 41), true, i))]);
        await factory.SeedAsync(
            user.Result(failing, now.AddMinutes(-3), true, 100),
            // A failed check can have a response time, which must not look like a good one.
            user.Result(failing, now.AddMinutes(-2), false, 5),
            user.Result(failing, now.AddMinutes(-1), true, 120));

        var listed = (await user.Client.GetJsonAsync("/api/v1/monitors")).EnumerateArray()
            .ToDictionary(m => m.GetProperty("id").GetGuid(), Recent);

        listed[busy].Should().Equal(Enumerable.Range(11, 30).Select(i => (int?)i));
        listed[failing].Should().Equal(100, null, 120);
        listed[untouched].Should().BeEmpty();
        Recent(await user.Client.GetJsonAsync($"/api/v1/monitors/{failing}")).Should().Equal(100, null, 120);
    }

    [Fact]
    public async Task Recent_checks_never_come_from_another_account()
    {
        var owner = await factory.NewUserAsync();
        var intruder = await factory.NewUserAsync();
        var theirs = await owner.CreateMonitorAsync();
        var mine = await intruder.CreateMonitorAsync();
        await factory.SeedAsync(owner.Result(theirs, DateTimeOffset.UtcNow.AddMinutes(-1), true, 777));

        var listed = (await intruder.Client.GetJsonAsync("/api/v1/monitors")).EnumerateArray().ToList();

        listed.Should().ContainSingle().Which.GetProperty("id").GetGuid().Should().Be(mine);
        Recent(listed[0]).Should().BeEmpty();
    }

    private static List<int?> Recent(JsonElement monitor) =>
    [
        .. monitor.GetProperty("recentResponseMs").EnumerateArray()
            .Select(v => v.ValueKind == JsonValueKind.Null ? (int?)null : v.GetInt32()),
    ];

    private static string Header(HttpResponseMessage response, string name) =>
        string.Join(",", response.Headers.GetValues(name));

    private Task<HttpResponseMessage> SendFromAsync(
        string origin, HttpMethod method, string url, bool preflight = false)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Add("Origin", origin);
        if (preflight)
        {
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
        }

        return factory.CreateApiClient().SendAsync(request);
    }
}

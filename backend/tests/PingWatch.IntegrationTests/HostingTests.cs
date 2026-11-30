using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.IntegrationTests;

/// <summary>What the API needs to run in production: health, a trusted proxy and startup migrations.</summary>
[Collection(ApiCollection.Name)]
public class HostingTests(ApiFactory factory)
{
    private const string Proxy = "10.250.0.10";

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_need_no_sign_in(string path)
    {
        var response = await factory.CreateApiClient().GetAsync(path);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Healthy");
    }

    [Fact]
    public async Task Without_its_database_the_api_is_live_but_not_ready()
    {
        using var host = HostWith(
            ("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=none;Username=none;Timeout=2"));
        var client = Client(host, "10.0.0.1");

        var live = await client.GetAsync("/health/live");
        var ready = await client.GetAsync("/health/ready");

        live.StatusCode.Should().Be(HttpStatusCode.OK);
        ready.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        (await ready.Content.ReadAsStringAsync()).Should().Be("Unhealthy", "no details are given away");
    }

    // ::ffff: is how an IPv4 proxy looks to a server listening on IPv6, as in a container.
    [Theory]
    [InlineData(Proxy)]
    [InlineData("::ffff:" + Proxy)]
    public async Task Behind_the_trusted_proxy_each_visitor_has_their_own_rate_limit(string seenAs)
    {
        using var host = HostWith(("ReverseProxy:Address", Proxy));
        var client = Client(host, seenAs);

        (await SignInAttemptsAsync(client, "203.0.113.1", 6)).Should()
            .Equal(401, 401, 401, 401, 401, 429);
        (await SignInAttemptsAsync(client, "203.0.113.2", 1)).Should().Equal(401);
    }

    // A caller can send the header too. Only what the proxy appended, at the end, counts.
    [Fact]
    public async Task Addresses_a_visitor_puts_in_the_header_are_ignored()
    {
        using var host = HostWith(("ReverseProxy:Address", Proxy));
        var client = Client(host, Proxy);

        var statuses = new List<int>();
        for (var i = 1; i <= 6; i++)
        {
            statuses.AddRange(await SignInAttemptsAsync(client, $"198.51.100.{i}, 203.0.113.7", 1));
        }

        statuses.Should().Equal(401, 401, 401, 401, 401, 429);
    }

    [Theory]
    [InlineData(Proxy, "10.9.9.9")]
    // The framework trusts loopback unless told otherwise.
    [InlineData(Proxy, "127.0.0.1")]
    [InlineData(null, "10.9.9.8")]
    public async Task Anyone_else_cannot_choose_their_address(string? proxy, string caller)
    {
        using var host = proxy is null ? HostWith() : HostWith(("ReverseProxy:Address", proxy));
        var client = Client(host, caller);

        var statuses = new List<int>();
        for (var i = 1; i <= 6; i++)
        {
            statuses.AddRange(await SignInAttemptsAsync(client, $"203.0.113.{i}", 1));
        }

        statuses.Should().Equal(401, 401, 401, 401, 401, 429);
    }

    [Fact]
    public void A_proxy_setting_that_is_not_an_address_stops_the_start()
    {
        using var host = HostWith(("ReverseProxy:Address", "caddy"));

        var start = () => host.Services;

        start.Should().Throw<InvalidOperationException>().WithMessage("*ReverseProxy:Address*");
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public async Task The_database_is_migrated_at_startup_only_when_asked(string? setting, bool migrated)
    {
        var connection = new NpgsqlConnectionStringBuilder(ConnectionString())
        {
            Database = $"fresh_{Guid.NewGuid():N}",
        }.ConnectionString;
        var settings = new List<(string, string)> { ("ConnectionStrings:Default", connection) };
        if (setting is not null)
        {
            settings.Add(("Database:MigrateOnStartup", setting));
        }

        using var host = HostWith([.. settings]);
        await using var scope = host.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PingWatchDbContext>();

        var applied = await db.Database.GetAppliedMigrationsAsync();

        applied.Should().BeEquivalentTo(migrated ? db.Database.GetMigrations() : []);
    }

    [Fact]
    public async Task Requests_are_logged_without_query_strings_and_quiet_health_probes()
    {
        var folder = Directory.CreateTempSubdirectory("pingwatch-logs-");
        try
        {
            using (var host = HostWith(("LogFile:Path", Path.Combine(folder.FullName, "api-.log"))))
            {
                var client = Client(host, ApiFactory.NewIp());
                await client.GetAsync("/api/v1/monitors?token=do-not-log-me");
                await client.GetAsync("/health/live");
            }

            // Each line is flushed as it is written. The host may still hold the file open.
            await using var file = new FileStream(
                folder.GetFiles("api-*.log").Single().FullName,
                FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            var log = await reader.ReadToEndAsync();

            log.Should().Contain("\"RequestPath\":\"/api/v1/monitors\"").And.Contain("\"StatusCode\":401");
            log.Should().NotContain("do-not-log-me").And.NotContain("/health/live");
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private string ConnectionString() =>
        factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Default")!;

    private WebApplicationFactory<Program> HostWith(params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(builder =>
        {
            foreach (var (key, value) in settings)
            {
                builder.UseSetting(key, value);
            }
        });

    // The factory's test filter takes the connection's address from X-Test-Ip.
    private static HttpClient Client(WebApplicationFactory<Program> host, string remoteAddress)
    {
        var client = host.CreateClient(
            new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Add("X-Test-Ip", remoteAddress);

        return client;
    }

    private static async Task<List<int>> SignInAttemptsAsync(HttpClient client, string forwardedFor, int count)
    {
        var statuses = new List<int>();
        for (var i = 0; i < count; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
            {
                Content = JsonContent.Create(new { email = "nobody@example.com", password = "not-the-password" }),
            };
            request.Headers.Add("X-Forwarded-For", forwardedFor);
            var response = await client.SendAsync(request);
            statuses.Add((int)response.StatusCode);
        }

        return statuses;
    }
}

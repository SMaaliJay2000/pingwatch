using System.Net;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using PingWatch.Application.Checks;
using PingWatch.Domain;
using PingWatch.Infrastructure.Checks;
using static PingWatch.UnitTests.CheckTestSupport;

namespace PingWatch.UnitTests;

public class RateCapTests
{
    [Fact]
    public void Defaults_are_one_check_a_second_per_host_and_five_per_address()
    {
        var options = new CheckLimitOptions();

        options.PerHostPerMinute.Should().Be(60);
        options.PerAddressPerMinute.Should().Be(300);
    }

    [Fact]
    public void Each_host_has_its_own_budget_however_it_is_spelled()
    {
        using var limiter = Limiter(perHost: 3);

        limiter.AcquireHost("shop.test");
        limiter.AcquireHost("WWW.SHOP.test");
        limiter.AcquireHost("shop.test.");
        var fourth = () => limiter.AcquireHost("Shop.Test");

        fourth.Should().Throw<TargetBusyException>();
        limiter.AcquireHost("api.shop.test");
        limiter.AcquireHost("wwwshop.test");
    }

    [Fact]
    public void An_address_has_one_budget_including_its_ipv6_mapped_form()
    {
        using var limiter = Limiter(perAddress: 2);

        limiter.AcquireAddress(IPAddress.Parse("93.184.215.14"));
        limiter.AcquireAddress(IPAddress.Parse("::ffff:93.184.215.14"));
        var third = () => limiter.AcquireAddress(IPAddress.Parse("93.184.215.14"));

        third.Should().Throw<TargetBusyException>();
        limiter.AcquireAddress(IPAddress.Parse("93.184.215.15"));
    }

    [Theory]
    [InlineData(MonitorType.Http)]
    [InlineData(MonitorType.Keyword)]
    [InlineData(MonitorType.Tcp)]
    [InlineData(MonitorType.Ssl)]
    public async Task Every_check_type_is_capped_without_reporting_downtime(MonitorType type)
    {
        await using var server = new TestHttpServer(_ => new Reply(Body: "ok"));
        await using var engine = Engine(
            new SsrfGuard(new FakeDns(), AllowTestServer), o => o.PerHostPerMinute = 1);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == type);
        var job = type switch
        {
            MonitorType.Http => HttpJob(server.Url()),
            MonitorType.Keyword => KeywordJob(server.Url(), "ok"),
            _ => SocketJob(type, "127.0.0.1", server.Port),
        };

        await runner.RunAsync(job, CancellationToken.None);
        var second = () => runner.RunAsync(job, CancellationToken.None);

        // An exception, not a down result.
        await second.Should().ThrowAsync<TargetBusyException>();
        server.Requests.Count.Should().BeLessThanOrEqualTo(1);
    }

    [Fact]
    public async Task Nothing_reaches_a_target_over_its_budget()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        await using var engine = Engine(
            new SsrfGuard(new FakeDns(), AllowTestServer), o => o.PerHostPerMinute = 3);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 20).Select(async _ =>
        {
            try
            {
                return (await runner.RunAsync(HttpJob(server.Url()), CancellationToken.None)).IsUp;
            }
            catch (TargetBusyException)
            {
                return false;
            }
        }));

        outcomes.Count(sent => sent).Should().Be(3);
        server.Requests.Should().HaveCount(3);
    }

    [Fact]
    public async Task A_check_counts_once_however_often_it_is_redirected_within_a_host()
    {
        // The scheduler plans on one unit per check, so a normal redirect must not cost two.
        await using var server = new TestHttpServer(
            path => path == "/" ? new Reply(302, Location: "/home") : new Reply());
        await using var engine = Engine(new SsrfGuard(new FakeDns(), AllowTestServer), o =>
        {
            o.PerHostPerMinute = 2;
            o.PerAddressPerMinute = 2;
        });
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);
        var job = HttpJob(server.Url());

        (await runner.RunAsync(job, CancellationToken.None)).IsUp.Should().BeTrue();
        (await runner.RunAsync(job, CancellationToken.None)).IsUp.Should().BeTrue();
        var third = () => runner.RunAsync(job, CancellationToken.None);

        await third.Should().ThrowAsync<TargetBusyException>();
        server.Requests.Should().HaveCount(4);
    }

    [Fact]
    public async Task A_redirect_loop_is_still_limited_to_five_hops()
    {
        await using var server = new TestHttpServer(_ => new Reply(302, Location: "/again"));
        await using var engine = Engine(
            new SsrfGuard(new FakeDns(), AllowTestServer), o => o.PerHostPerMinute = 1);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);

        var result = await runner.RunAsync(HttpJob(server.Url()), CancellationToken.None);

        result.Error.Should().Be("More than 5 redirects.");
        server.Requests.Should().HaveCount(6);
    }

    [Fact]
    public async Task Redirecting_through_other_hosts_cannot_get_around_a_targets_cap()
    {
        await using var victim = new TestHttpServer(_ => new Reply());
        await using var redirector = new TestHttpServer(
            _ => new Reply(302, Location: $"http://victim.test:{victim.Port}/"));
        var dns = new FakeDns().Answer("victim.test", ["127.0.0.1"]).Answer("redirector.test", ["127.0.0.1"]);
        await using var engine = Engine(new SsrfGuard(dns, AllowTestServer), o => o.PerHostPerMinute = 1);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);

        await runner.RunAsync(HttpJob($"http://victim.test:{victim.Port}/"), CancellationToken.None);
        var viaRedirect = () => runner.RunAsync(
            HttpJob($"http://redirector.test:{redirector.Port}/"), CancellationToken.None);

        await viaRedirect.Should().ThrowAsync<TargetBusyException>();
        victim.Requests.Should().HaveCount(1);
    }

    [Fact]
    public async Task Many_names_for_one_server_share_the_address_budget()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        var dns = new FakeDns();
        foreach (var name in new[] { "a.test", "b.test", "c.test" })
        {
            dns.Answer(name, ["127.0.0.1"]);
        }

        await using var engine = Engine(new SsrfGuard(dns, AllowTestServer), o => o.PerAddressPerMinute = 2);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);
        Task<CheckRunResult> Check(string name) =>
            runner.RunAsync(HttpJob($"http://{name}:{server.Port}/"), CancellationToken.None);

        await Check("a.test");
        await Check("b.test");
        var third = () => Check("c.test");

        await third.Should().ThrowAsync<TargetBusyException>();
        server.Requests.Should().HaveCount(2);
    }

    [Fact]
    public async Task Blocked_targets_are_reported_as_blocked_and_use_no_budget()
    {
        // A public-looking name that turns internal after its first answer.
        await using var server = new TestHttpServer(_ => new Reply());
        var dns = new FakeDns().Answer("turns.test", ["127.0.0.1"], ["10.0.0.1"]);
        await using var engine = Engine(new SsrfGuard(dns, AllowTestServer), o => o.PerHostPerMinute = 1);
        var runner = engine.GetServices<ICheckRunner>().Single(r => r.Type == MonitorType.Http);
        var job = HttpJob($"http://turns.test:{server.Port}/");
        await runner.RunAsync(job, CancellationToken.None);

        for (var i = 0; i < 3; i++)
        {
            var result = await runner.RunAsync(job, CancellationToken.None);

            result.Error.Should().Be(SsrfGuard.BlockedMessage);
        }
    }

    [Fact]
    public async Task The_guard_alone_is_not_capped_so_alert_delivery_can_use_it()
    {
        await using var server = new TestHttpServer(_ => new Reply());
        var guard = new SsrfGuard(new FakeDns(), AllowTestServer);

        for (var i = 0; i < 100; i++)
        {
            using var socket = await guard.ConnectAsync("127.0.0.1", server.Port, CancellationToken.None);
        }
    }

    [Fact]
    public void No_check_runner_can_connect_around_the_cap()
    {
        var parameters = typeof(CheckConnector).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ICheckRunner).IsAssignableFrom(t))
            .SelectMany(t => t.GetConstructors())
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .ToList();

        parameters.Should().NotBeEmpty().And.NotContain(typeof(SsrfGuard));
    }

    private static TargetRateLimiter Limiter(int perHost = 1_000, int perAddress = 1_000) =>
        new(Options.Create(new CheckLimitOptions { PerHostPerMinute = perHost, PerAddressPerMinute = perAddress }));
}

using Microsoft.EntityFrameworkCore;
using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

/// <summary>
/// The scheduler spaces monitors that share a host so they fit the cap (60 a minute by default,
/// scheduled at 90% of it = 54).
/// </summary>
[Collection(EngineCollection.Name)]
public class FairShareTests(EngineFixture engine) : IAsyncLifetime
{
    public Task InitializeAsync() => engine.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    // 27 monitors every 30 s ask for exactly 54 checks a minute: nothing changes.
    [InlineData(27, 30)]
    // Twice as many are stretched to half as often.
    [InlineData(54, 60)]
    [InlineData(108, 120)]
    public async Task Monitors_of_a_busy_host_are_all_slowed_equally(int count, int expectedSeconds)
    {
        var account = await engine.AddAccountAsync(PlanTier.Pro);
        await AddAsync(account, count, "https://busy.test/page", intervalSec: 30);

        await ClaimAllAsync();

        var delays = await DelaysAsync();
        delays.Should().HaveCount(count).And.OnlyContain(d => Math.Abs(d - expectedSeconds) < 0.001);
    }

    [Fact]
    public async Task The_scheduled_rate_for_a_host_stays_under_the_cap_across_accounts_and_intervals()
    {
        var pro = await engine.AddAccountAsync(PlanTier.Pro);
        var starter = await engine.AddAccountAsync(PlanTier.Starter);
        await AddAsync(pro, 60, "https://busy.test/a", intervalSec: 30);
        await AddAsync(starter, 100, "https://busy.test/b", intervalSec: 120);

        await ClaimAllAsync();

        var delays = await DelaysAsync();
        delays.Sum(d => 60 / d).Should().BeApproximately(54, 0.01);
        // The accounts ask for 120 and 50 a minute. Both want more than half, so each gets 27.
        delays.Distinct().Select(d => Math.Round(d, 1)).Should().BeEquivalentTo([133.3, 222.2]);
    }

    [Fact]
    public async Task Another_accounts_monitors_cannot_slow_a_modest_one()
    {
        var owner = await engine.AddAccountAsync(PlanTier.Starter);
        var mine = await engine.AddMonitorAsync(
            owner, m => (m.Url, m.IntervalSec) = ("https://shop.test", 60));
        var crowd = await engine.AddAccountAsync(PlanTier.Pro);
        await AddAsync(crowd, 100, "https://shop.test/x", intervalSec: 30);

        await ClaimAllAsync();

        (await DelayAsync(mine.Id)).Should().Be(60);
        // What the owner doesn't use isn't wasted: the other account gets the remaining 53 a minute.
        (await DelaysAsync()).Sum(d => 60 / d).Should().BeApproximately(54, 0.01);
    }

    [Fact]
    public async Task The_budget_left_by_small_accounts_is_shared_by_the_large_ones()
    {
        // Demands of 2, 10, 40 and 100 a minute against 54: the two small ones keep theirs,
        // and the two large ones get 21 each.
        var rates = new[] { 2, 10, 40, 100 };
        var accounts = new List<(Account Account, int Asked)>();
        foreach (var asked in rates)
        {
            var account = await engine.AddAccountAsync(PlanTier.Pro);
            accounts.Add((account, asked));
            await AddAsync(account, asked / 2, "https://shop.test", intervalSec: 30);
        }

        await ClaimAllAsync();

        foreach (var (account, asked) in accounts)
        {
            var times = await engine.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
                .Where(m => m.AccountId == account.Id).Select(m => m.NextCheckAt).ToListAsync());

            times.Sum(next => 60 / (next - engine.Time.Now).TotalSeconds)
                .Should().BeApproximately(Math.Min(asked, 21), 0.01, "the account asked for {0}", asked);
        }
    }

    [Fact]
    public async Task Different_spellings_of_one_host_share_its_budget()
    {
        var account = await engine.AddAccountAsync(PlanTier.Pro);
        string[] urls =
        [
            "https://busy.test", "http://BUSY.test/", "https://www.busy.test/a?b=1", "https://busy.test.:8443/x",
            "HTTPS://Www.Busy.Test#top",
        ];
        for (var i = 0; i < 50; i++)
        {
            var url = urls[i % urls.Length];
            await engine.AddMonitorAsync(account, m => (m.Url, m.IntervalSec) = (url, 30));
        }

        await engine.SaveAsync([.. Enumerable.Range(0, 4).Select(i => Monitor(account, null, 30, m =>
        {
            m.Type = i % 2 == 0 ? MonitorType.Tcp : MonitorType.Ssl;
            m.Host = "WWW.busy.test.";
        }))]);

        await ClaimAllAsync();

        (await DelaysAsync()).Should().OnlyContain(d => Math.Abs(d - 60) < 0.001);
    }

    [Fact]
    public async Task Other_hosts_paused_monitors_and_rare_checks_are_not_slowed()
    {
        var account = await engine.AddAccountAsync(PlanTier.Pro);
        await AddAsync(account, 108, "https://busy.test", intervalSec: 30);
        var other = await engine.AddMonitorAsync(account, m => (m.Url, m.IntervalSec) = ("https://calm.test", 30));
        var subdomain = await engine.AddMonitorAsync(
            account, m => (m.Url, m.IntervalSec) = ("https://api.busy.test", 30));
        var daily = await engine.AddMonitorAsync(account, m =>
        {
            m.Type = MonitorType.Ssl;
            m.Host = "busy.test";
            m.IntervalSec = 86_400;
        });
        // Paused monitors on another host must not count against it.
        await AddAsync(account, 100, "https://calm.test", intervalSec: 30, m => m.Status = MonitorStatus.Paused);

        await ClaimAllAsync();

        (await DelayAsync(other.Id)).Should().Be(30);
        (await DelayAsync(subdomain.Id)).Should().Be(30);
        (await DelayAsync(daily.Id)).Should().Be(86_400);
    }

    [Fact]
    public async Task Demand_uses_the_interval_the_plan_allows()
    {
        // Stored as every 30 s, but the Free plan runs them every 300 s: 20 a minute, well under the cap.
        await AddAsync(await engine.AddAccountAsync(), 100, "https://busy.test", intervalSec: 30);

        await ClaimAllAsync();

        (await DelaysAsync()).Should().OnlyContain(d => d == 300);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("")]
    [InlineData("https://[2606:4700:4700::1111]:8443/x")]
    public async Task Every_due_monitor_is_claimed_whatever_its_url_looks_like(string url)
    {
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync(), m => m.Url = url);

        var jobs = await ClaimAllAsync();

        jobs.Select(j => j.MonitorId).Should().Equal(monitor.Id);
    }

    private UptimeMonitor Monitor(
        Account account, string? url, int intervalSec, Action<UptimeMonitor>? change = null)
    {
        var monitor = new UptimeMonitor
        {
            AccountId = account.Id,
            Name = "m",
            Url = url,
            IntervalSec = intervalSec,
            NextCheckAt = engine.Time.Now.AddSeconds(-1),
        };
        change?.Invoke(monitor);
        return monitor;
    }

    private Task AddAsync(
        Account account, int count, string url, int intervalSec, Action<UptimeMonitor>? change = null) =>
        engine.SaveAsync([.. Enumerable.Range(0, count).Select(_ => Monitor(account, url, intervalSec, change))]);

    private Task<IReadOnlyList<CheckJob>> ClaimAllAsync() =>
        engine.WithScopeAsync<ICheckStore, IReadOnlyList<CheckJob>>(
            store => store.ClaimDueAsync(1_000, engine.Time.Now, CancellationToken.None));

    /// <summary>Seconds until the next check, for every claimed monitor.</summary>
    private async Task<List<double>> DelaysAsync()
    {
        var times = await engine.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Status != MonitorStatus.Paused).Select(m => m.NextCheckAt).ToListAsync());

        return [.. times.Select(t => (t - engine.Time.Now).TotalSeconds)];
    }

    private async Task<double> DelayAsync(Guid id) =>
        ((await engine.ReloadAsync(id)).NextCheckAt - engine.Time.Now).TotalSeconds;
}

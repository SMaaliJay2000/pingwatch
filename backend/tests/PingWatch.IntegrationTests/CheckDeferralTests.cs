using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

[Collection(EngineCollection.Name)]
public class CheckDeferralTests(EngineFixture engine) : IAsyncLifetime
{
    public Task InitializeAsync() => engine.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Theory]
    // A suspect monitor must not be pushed over the edge by a check that never happened.
    [InlineData(MonitorStatus.Up, 1, 60)]
    [InlineData(MonitorStatus.Pending, 0, 60)]
    [InlineData(MonitorStatus.Down, 2, 60)]
    // A daily monitor must not wait until tomorrow.
    [InlineData(MonitorStatus.Up, 0, 86_400)]
    public async Task A_skipped_check_records_nothing_and_is_retried_soon(
        MonitorStatus status, int failures, int scheduledInSeconds)
    {
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync(), m =>
        {
            m.Status = status;
            m.ConsecutiveFailures = failures;
            m.NextCheckAt = engine.Time.Now.AddSeconds(scheduledInSeconds);
        });

        await ExecuteAsync(CheckJob.From(monitor), new StubRunner(() => throw new TargetBusyException()));

        var saved = await engine.ReloadAsync(monitor.Id);
        saved.Status.Should().Be(status);
        saved.ConsecutiveFailures.Should().Be(failures);
        saved.LastCheckedAt.Should().BeNull();
        saved.NextCheckAt.Should()
            .BeOnOrAfter(engine.Time.Now.AddSeconds(30))
            .And.BeOnOrBefore(engine.Time.Now.AddSeconds(90));
        (await engine.WithDbAsync(db => db.CheckResults.IgnoreQueryFilters().CountAsync())).Should().Be(0);
        (await engine.WithDbAsync(db => db.Incidents.IgnoreQueryFilters().CountAsync())).Should().Be(0);
        engine.Events.All.Should().BeEmpty();
    }

    [Fact]
    public async Task Retry_times_are_spread_out_so_no_monitor_always_loses()
    {
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync());
        var times = new HashSet<DateTimeOffset>();

        for (var i = 0; i < 20; i++)
        {
            await ExecuteAsync(CheckJob.From(monitor), new StubRunner(() => throw new TargetBusyException()));
            times.Add((await engine.ReloadAsync(monitor.Id)).NextCheckAt);
        }

        times.Count.Should().BeGreaterThan(5);
    }

    [Fact]
    public async Task A_paused_monitor_is_not_rescheduled()
    {
        var scheduled = engine.Time.Now.AddHours(1);
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync(), m =>
        {
            m.Status = MonitorStatus.Paused;
            m.NextCheckAt = scheduled;
        });

        await ExecuteAsync(CheckJob.From(monitor), new StubRunner(() => throw new TargetBusyException()));

        (await engine.ReloadAsync(monitor.Id)).NextCheckAt.Should().Be(scheduled);
    }

    [Fact]
    public async Task A_check_that_runs_is_recorded_as_usual()
    {
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync());

        await ExecuteAsync(CheckJob.From(monitor), new StubRunner(() => new CheckRunResult(true, 200, 10)));

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Up);
        (await engine.WithDbAsync(db => db.CheckResults.IgnoreQueryFilters().CountAsync())).Should().Be(1);
    }

    private Task<bool> ExecuteAsync(CheckJob job, ICheckRunner runner) =>
        engine.WithScopeAsync<IServiceProvider, bool>(async services =>
        {
            var executor = new CheckExecutor(
                [runner],
                services.GetRequiredService<CheckResultProcessor>(),
                services.GetRequiredService<ICheckStore>(),
                engine.Time);
            await executor.ExecuteAsync(job, CancellationToken.None);
            return true;
        });

    private sealed class StubRunner(Func<CheckRunResult> run) : ICheckRunner
    {
        public MonitorType Type => MonitorType.Http;

        public Task<CheckRunResult> RunAsync(CheckJob job, CancellationToken cancellationToken) =>
            Task.FromResult(run());
    }
}

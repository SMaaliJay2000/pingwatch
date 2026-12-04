using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

/// <summary>A heartbeat from its first ping to an outage and back, against a real database.</summary>
[Collection(EngineCollection.Name)]
public class HeartbeatEngineTests(EngineFixture engine) : IAsyncLifetime
{
    private const int Period = 3_600;
    private const int Grace = 600;

    public Task InitializeAsync() => engine.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task A_new_heartbeat_waits_for_its_first_ping()
    {
        var monitor = await AddHeartbeatAsync();
        Advance(86_400 * 40);

        (await ClaimAsync()).Should().BeEmpty();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Pending);
    }

    [Fact]
    public async Task A_ping_marks_it_up_and_nothing_is_due_before_the_deadline()
    {
        var monitor = await AddHeartbeatAsync();

        (await PingAsync(monitor)).Should().BeTrue();

        var pinged = await engine.ReloadAsync(monitor.Id);
        pinged.Status.Should().Be(MonitorStatus.Up);
        pinged.LastPingAt.Should().Be(engine.Time.Now);
        pinged.LastCheckedAt.Should().Be(engine.Time.Now);
        pinged.NextCheckAt.Should().Be(engine.Time.Now.AddSeconds(Period + Grace));
        (await ResultsAsync()).Should().ContainSingle().Which.IsUp.Should().BeTrue();

        Advance(Period + Grace - 1);
        (await ClaimAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_missed_ping_is_looked_at_twice_then_opens_one_incident_and_alerts()
    {
        var monitor = await AddHeartbeatAsync();
        var channel = await LinkAsync(monitor);
        await PingAsync(monitor);
        Advance(Period + Grace);

        await RunDueAsync();

        var first = await engine.ReloadAsync(monitor.Id);
        first.Status.Should().Be(MonitorStatus.Up, "the ping may be just about to arrive");
        first.NextCheckAt.Should().Be(engine.Time.Now.Add(CheckRules.RetryDelay));
        (await ResultsAsync()).Should().ContainSingle("only the ping is recorded so far");
        (await IncidentsAsync()).Should().BeEmpty();

        Advance(20);
        await RunDueAsync();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Down);
        var incident = (await IncidentsAsync()).Single();
        incident.Cause.Should().Be("No ping arrived in time.");
        (await ResultsAsync()).Where(r => !r.IsUp).Should().ContainSingle("one missed period is one failure");
        (await QueueAsync()).Select(d => (d.ChannelId, d.Kind))
            .Should().Equal((channel.Id, DeliveryKind.Down));

        // Still silent a period later: another failure, the same incident, no new alert.
        Advance(Period);
        await RunDueAsync();

        (await ResultsAsync()).Count(r => !r.IsUp).Should().Be(2);
        (await IncidentsAsync()).Should().ContainSingle();
        (await QueueAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task The_next_ping_closes_the_incident_and_sends_a_recovery_alert()
    {
        var monitor = await AddHeartbeatAsync();
        await LinkAsync(monitor);
        await GoDownAsync(monitor);
        Advance(120);

        await PingAsync(monitor);

        var recovered = await engine.ReloadAsync(monitor.Id);
        recovered.Status.Should().Be(MonitorStatus.Up);
        recovered.NextCheckAt.Should().Be(engine.Time.Now.AddSeconds(Period + Grace));
        var incident = (await IncidentsAsync()).Single();
        incident.ResolvedAt.Should().Be(engine.Time.Now);
        incident.DurationSec.Should().Be(120);
        (await QueueAsync()).Select(d => d.Kind).Should().BeEquivalentTo([DeliveryKind.Down, DeliveryKind.Up]);
        engine.Events.All.Should().ContainSingle(e => e is MonitorRecovered);
    }

    [Fact]
    public async Task The_sent_alert_describes_the_heartbeat_without_its_address()
    {
        var monitor = await AddHeartbeatAsync();
        await LinkAsync(monitor);
        await GoDownAsync(monitor);

        await DeliverAsync();

        var message = engine.Sender.Sent.Single().Message;
        message.Monitor.Target.Should().Be("Heartbeat, expected every 1 hour");
        System.Text.Encoding.UTF8.GetString(WebhookPayload.Serialize(message))
            .Should().NotContain(monitor.HeartbeatToken!);
        AlertText.Details(message).Should().NotContain(monitor.HeartbeatToken!);
    }

    [Fact]
    public async Task A_ping_that_arrives_after_the_miss_was_claimed_cancels_it()
    {
        var monitor = await AddHeartbeatAsync();
        await PingAsync(monitor);
        Advance(Period + Grace);
        var job = (await ClaimAsync()).Single();

        await PingAsync(monitor);
        await ExecuteAsync(job);

        var after = await engine.ReloadAsync(monitor.Id);
        after.Status.Should().Be(MonitorStatus.Up);
        after.ConsecutiveFailures.Should().Be(0);
        after.NextCheckAt.Should().Be(engine.Time.Now.AddSeconds(Period + Grace));
        (await ResultsAsync()).Should().OnlyContain(r => r.IsUp);
    }

    [Fact]
    public async Task A_ping_between_the_two_looks_means_no_outage()
    {
        var monitor = await AddHeartbeatAsync();
        await PingAsync(monitor);
        Advance(Period + Grace);
        await RunDueAsync();

        Advance(5);
        await PingAsync(monitor);
        Advance(20);

        (await ClaimAsync()).Should().BeEmpty();
        (await IncidentsAsync()).Should().BeEmpty();
        (await engine.ReloadAsync(monitor.Id)).ConsecutiveFailures.Should().Be(0);
    }

    [Fact]
    public async Task A_paused_heartbeat_ignores_pings_and_resuming_gives_a_full_period()
    {
        var monitor = await AddHeartbeatAsync();
        await PingAsync(monitor);
        var pingedAt = engine.Time.Now;
        await ChangeAsync(monitor, m => m.Pause());
        Advance(86_400);

        (await PingAsync(monitor)).Should().BeTrue("the address is known, so the job gets no error");
        (await ClaimAsync()).Should().BeEmpty();
        (await engine.ReloadAsync(monitor.Id)).LastPingAt.Should().Be(pingedAt);
        (await ResultsAsync()).Should().HaveCount(1);

        await ChangeAsync(monitor, m => m.Resume(engine.Time.Now));
        (await ClaimAsync()).Should().BeEmpty();

        Advance(Period + Grace);
        await RunDueAsync();
        Advance(20);
        await RunDueAsync();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Down);
    }

    [Fact]
    public async Task An_unknown_token_changes_nothing()
    {
        var monitor = await AddHeartbeatAsync();

        (await engine.WithScopeAsync<CheckResultProcessor, bool>(
            p => p.PingAsync(HeartbeatRules.NewToken(), CancellationToken.None))).Should().BeFalse();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Pending);
        (await ResultsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Missed_heartbeats_and_other_checks_share_the_claim_limit()
    {
        var account = await engine.AddAccountAsync();
        var beats = new[] { await AddHeartbeatAsync(account), await AddHeartbeatAsync(account) };
        foreach (var beat in beats)
        {
            await PingAsync(beat);
        }

        Advance(Period + Grace);
        await engine.AddMonitorAsync(account);
        await engine.AddMonitorAsync(account);

        var first = await ClaimAsync(3);
        var rest = await ClaimAsync(10);

        first.Should().HaveCount(3);
        first.Count(j => j.Type == MonitorType.Heartbeat).Should().Be(2);
        rest.Should().ContainSingle().Which.Type.Should().Be(MonitorType.Http);
    }

    [Fact]
    public async Task A_claim_limit_filled_by_heartbeats_leaves_other_checks_due()
    {
        var account = await engine.AddAccountAsync();
        var beat = await AddHeartbeatAsync(account);
        await PingAsync(beat);
        Advance(Period + Grace);
        var site = await engine.AddMonitorAsync(account);

        (await ClaimAsync(1)).Should().ContainSingle().Which.MonitorId.Should().Be(beat.Id);

        (await engine.ReloadAsync(site.Id)).NextCheckAt.Should().Be(site.NextCheckAt);
    }

    [Fact]
    public async Task A_job_at_set_times_is_late_when_its_first_slot_passes_with_no_ping()
    {
        var monitor = await AddAtSetTimesAsync();
        await LinkAsync(monitor);
        var deadline = monitor.NextCheckAt;
        monitor.LastPingAt.Should().BeNull();
        deadline.Should().BeAfter(engine.Time.Now);

        engine.Time.Now = deadline.AddSeconds(-1);
        (await ClaimAsync()).Should().BeEmpty("the slot and its grace have not passed");

        engine.Time.Now = deadline;
        await RunDueAsync();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Pending, "it is looked at once more");
        (await IncidentsAsync()).Should().BeEmpty();

        Advance(20);
        await RunDueAsync();

        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Down);
        (await IncidentsAsync()).Should().ContainSingle().Which.Cause.Should().Be("No ping arrived in time.");
        (await QueueAsync()).Should().ContainSingle().Which.Kind.Should().Be(DeliveryKind.Down);
    }

    [Fact]
    public async Task A_ping_after_a_missed_slot_recovers_it_and_waits_for_the_next_one()
    {
        var monitor = await AddAtSetTimesAsync();
        await LinkAsync(monitor);
        var firstDeadline = monitor.NextCheckAt;
        engine.Time.Now = firstDeadline;
        await RunDueAsync();
        Advance(20);
        await RunDueAsync();
        Advance(120);

        (await PingAsync(monitor)).Should().BeTrue();

        var recovered = await engine.ReloadAsync(monitor.Id);
        recovered.Status.Should().Be(MonitorStatus.Up);
        recovered.LastPingAt.Should().Be(engine.Time.Now);
        recovered.NextCheckAt.Should().Be(firstDeadline.AddDays(1), "the same time tomorrow, with the same grace");
        (await IncidentsAsync()).Should().ContainSingle().Which.ResolvedAt.Should().NotBeNull();
        (await QueueAsync()).Select(d => d.Kind).Should().BeEquivalentTo([DeliveryKind.Down, DeliveryKind.Up]);

        engine.Time.Now = recovered.NextCheckAt.AddSeconds(-1);
        (await ClaimAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_ping_a_little_late_but_inside_the_grace_means_no_outage()
    {
        var monitor = await AddAtSetTimesAsync();
        var deadline = monitor.NextCheckAt;
        engine.Time.Now = deadline.AddSeconds(-30);

        (await PingAsync(monitor)).Should().BeTrue();

        engine.Time.Now = deadline;
        (await ClaimAsync()).Should().BeEmpty("the job called in time");
        (await engine.ReloadAsync(monitor.Id)).Status.Should().Be(MonitorStatus.Up);
        (await IncidentsAsync()).Should().BeEmpty();
    }

    // Runs in UTC, every day, two hours from now, with a ten minute grace.
    private async Task<UptimeMonitor> AddAtSetTimesAsync()
    {
        var account = await engine.AddAccountAsync(PlanTier.Pro);
        var now = engine.Time.Now;

        return await engine.AddMonitorAsync(account, m =>
        {
            m.Type = MonitorType.Heartbeat;
            m.Url = null;
            m.Method = null;
            m.IntervalSec = 86_400;
            m.GraceSec = Grace;
            m.HeartbeatToken = HeartbeatRules.NewToken();
            m.ScheduleTimeZone = "UTC";
            m.ScheduleDays = [.. HeartbeatSchedule.EveryDay];
            m.ScheduleMinutes = [(now.UtcDateTime.Hour * 60 + now.UtcDateTime.Minute + 120) % 1_440];
            m.CreatedAt = now;
            m.ExpectPingAfter(now);
        });
    }

    private async Task<UptimeMonitor> AddHeartbeatAsync(Account? account = null) =>
        await engine.AddMonitorAsync(account ?? await engine.AddAccountAsync(PlanTier.Pro), m =>
        {
            m.Type = MonitorType.Heartbeat;
            m.Url = null;
            m.Method = null;
            m.IntervalSec = Period;
            m.GraceSec = Grace;
            m.HeartbeatToken = HeartbeatRules.NewToken();
        });

    private void Advance(int seconds) => engine.Time.Now = engine.Time.Now.AddSeconds(seconds);

    private Task<bool> PingAsync(UptimeMonitor monitor) =>
        engine.WithScopeAsync<CheckResultProcessor, bool>(
            p => p.PingAsync(monitor.HeartbeatToken!, CancellationToken.None));

    private Task<IReadOnlyList<CheckJob>> ClaimAsync(int limit = 100) =>
        engine.WithScopeAsync<ICheckStore, IReadOnlyList<CheckJob>>(
            store => store.ClaimDueAsync(limit, engine.Time.Now, CancellationToken.None));

    // With the registered runners, as the worker does it.
    private Task<int> ExecuteAsync(CheckJob job) =>
        engine.WithScopeAsync<IServiceProvider, int>(async services =>
        {
            var executor = ActivatorUtilities.CreateInstance<CheckExecutor>(services);
            await executor.ExecuteAsync(job, CancellationToken.None);
            return 0;
        });

    private async Task RunDueAsync() => await ExecuteAsync((await ClaimAsync()).Single());

    private async Task GoDownAsync(UptimeMonitor monitor)
    {
        await PingAsync(monitor);
        Advance(Period + Grace);
        await RunDueAsync();
        Advance(20);
        await RunDueAsync();
    }

    private async Task DeliverAsync()
    {
        var claimed = await engine.WithScopeAsync<IAlertStore, IReadOnlyList<AlertDelivery>>(
            store => store.ClaimDueAsync(10, 10, engine.Time.Now, TimeSpan.FromMinutes(2), CancellationToken.None));
        foreach (var delivery in claimed)
        {
            await engine.WithScopeAsync<AlertDeliveryProcessor, int>(async processor =>
            {
                await processor.DeliverAsync(delivery, CancellationToken.None);
                return 0;
            });
        }
    }

    private async Task<AlertChannel> LinkAsync(UptimeMonitor monitor)
    {
        var channel = new AlertChannel
        {
            AccountId = monitor.AccountId,
            Type = AlertChannelType.Webhook,
            ConfigJson = engine.Protector.Protect(new ChannelConfig(Url: "https://hooks.test/x")),
        };
        await engine.SaveAsync(channel);
        await engine.SaveAsync(new MonitorChannel
        {
            AccountId = monitor.AccountId, MonitorId = monitor.Id, ChannelId = channel.Id,
        });

        return channel;
    }

    private Task<int> ChangeAsync(UptimeMonitor monitor, Action<UptimeMonitor> change) =>
        engine.WithDbAsync(async db =>
        {
            var stored = await db.Monitors.IgnoreQueryFilters().SingleAsync(m => m.Id == monitor.Id);
            change(stored);
            return await db.SaveChangesAsync();
        });

    private Task<List<CheckResult>> ResultsAsync() =>
        engine.WithDbAsync(db => db.CheckResults.IgnoreQueryFilters().OrderBy(r => r.CheckedAt).ToListAsync());

    private Task<List<Incident>> IncidentsAsync() =>
        engine.WithDbAsync(db => db.Incidents.IgnoreQueryFilters().ToListAsync());

    private Task<List<AlertDelivery>> QueueAsync() =>
        engine.WithDbAsync(db => db.AlertQueue.IgnoreQueryFilters().ToListAsync());
}

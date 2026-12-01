using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Application.Checks;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

/// <summary>The alert queue against a real database: from a check result to alert_log.</summary>
[Collection(EngineCollection.Name)]
public class AlertQueueTests(EngineFixture engine) : IAsyncLifetime
{
    private static readonly CheckRunResult Passed = new(true, 200, 120);
    private static readonly CheckRunResult Failed = new(false, 503, 80, "HTTP 503");
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    public Task InitializeAsync() => engine.ResetAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task An_outage_queues_and_sends_one_down_and_one_recovery_alert_per_channel()
    {
        var (monitor, first) = await MonitorWithChannelAsync();
        var second = await LinkAsync(monitor);
        var job = CheckJob.From(monitor);

        await ProcessAsync(job, Failed);
        (await QueueAsync()).Should().BeEmpty("one failure is not an outage");
        await ProcessAsync(job, Failed);
        await ProcessAsync(job, Failed);

        (await QueueAsync()).Select(d => (d.ChannelId, d.Kind)).Should().BeEquivalentTo(
            [(first.Id, DeliveryKind.Down), (second.Id, DeliveryKind.Down)]);
        await DispatchAsync();

        engine.Time.Now = engine.Time.Now.AddSeconds(90);
        await ProcessAsync(job, Passed);
        await DispatchAsync();

        engine.Sender.Sent.Select(s => s.Message.Event).Should().Equal(
            AlertEvent.Down, AlertEvent.Down, AlertEvent.Recovered, AlertEvent.Recovered);
        var recovery = engine.Sender.Sent.Last().Message;
        recovery.Incident!.DurationSec.Should().Be(90);
        recovery.Incident.Cause.Should().Be("HTTP 503");
        recovery.Monitor.Target.Should().Be("https://example.com");
        (await QueueAsync()).Should().OnlyContain(d => d.Status == DeliveryStatus.Sent && d.LeasedUntil == null);

        var log = await LogAsync();
        log.Select(l => l.Type).Should().Equal(AlertType.Down, AlertType.Down, AlertType.Up, AlertType.Up);
        log.Should().OnlyContain(l =>
            l.Success && l.Error == null && l.AccountId == monitor.AccountId && l.IncidentId != null);
    }

    [Theory]
    [InlineData("Asia/Colombo")]
    [InlineData(null)]
    public async Task A_queued_alert_carries_the_accounts_time_zone(string? timeZone)
    {
        var (monitor, _) = await MonitorWithChannelAsync();
        await engine.WithDbAsync(db => db.Accounts.IgnoreQueryFilters()
            .Where(a => a.Id == monitor.AccountId)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.TimeZone, timeZone)));
        await GoDownAsync(monitor);

        await DispatchAsync();

        engine.Sender.Sent.Single().Message.TimeZone.Should().Be(timeZone);
    }

    [Fact]
    public async Task A_failing_channel_is_tried_four_times_and_every_attempt_is_logged()
    {
        var (monitor, _) = await MonitorWithChannelAsync();
        await GoDownAsync(monitor);
        engine.Sender.Failure = "The endpoint answered HTTP 500.";
        var start = engine.Time.Now;

        foreach (var wait in new[] { 0, 30, 120, 600 })
        {
            engine.Time.Now = engine.Time.Now.AddSeconds(wait - 1);
            if (wait > 0)
            {
                (await ClaimAsync()).Should().BeEmpty("the retry isn't due until {0} s have passed", wait);
            }

            engine.Time.Now = engine.Time.Now.AddSeconds(1);
            (await DispatchAsync()).Should().Be(1);
        }

        engine.Time.Now = engine.Time.Now.AddHours(1);
        (await DispatchAsync()).Should().Be(0);
        var delivery = (await QueueAsync()).Single();
        delivery.Status.Should().Be(DeliveryStatus.Failed);
        delivery.Attempts.Should().Be(4);
        var log = await LogAsync();
        log.Select(l => (l.SentAt - start).TotalSeconds).Should().Equal(0, 30, 150, 750);
        log.Should().OnlyContain(l => !l.Success && l.Error == "The endpoint answered HTTP 500.");
    }

    [Fact]
    public async Task Recovery_waits_until_the_down_alert_is_finished()
    {
        var (monitor, _) = await MonitorWithChannelAsync();
        var job = await GoDownAsync(monitor);
        engine.Sender.Failure = "no";
        await DispatchAsync();
        engine.Time.Now = engine.Time.Now.AddSeconds(5);
        await ProcessAsync(job, Passed);

        (await ClaimAsync()).Should().BeEmpty("the down alert is waiting for its retry");

        engine.Sender.Failure = null;
        engine.Time.Now = engine.Time.Now.AddSeconds(30);
        (await DispatchAsync()).Should().Be(1);
        (await DispatchAsync()).Should().Be(1);
        engine.Sender.Sent.Select(s => s.Message.Event)
            .Should().Equal(AlertEvent.Down, AlertEvent.Down, AlertEvent.Recovered);
    }

    [Fact]
    public async Task Alerts_are_stored_only_if_the_change_that_caused_them_is()
    {
        var (monitor, channel) = await MonitorWithChannelAsync();

        // Both stores from one scope, as in the check processor.
        var save = () => engine.WithScopeAsync<IServiceProvider, int>(
            services => services.GetRequiredService<ICheckStore>().WithMonitorLockAsync<int>(
                monitor.Id,
                async _ =>
                {
                    await services.GetRequiredService<IAlertStore>()
                        .EnqueueAsync([Delivery(monitor, channel)], CancellationToken.None);
                    throw new InvalidOperationException("the save fails");
                },
                CancellationToken.None));

        await save.Should().ThrowAsync<InvalidOperationException>().WithMessage("the save fails");
        (await QueueAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task A_channel_gets_each_key_once()
    {
        var (monitor, channel) = await MonitorWithChannelAsync();

        (await EnqueueAsync(Delivery(monitor, channel, "a"))).Should().Be(1);
        (await EnqueueAsync(Delivery(monitor, channel, "a"), Delivery(monitor, channel, "b"))).Should().Be(1);

        (await QueueAsync()).Select(d => d.DedupeKey).Should().BeEquivalentTo("a", "b");
    }

    [Fact]
    public async Task An_ssl_warning_is_sent_once_however_many_checks_raise_it()
    {
        var (monitor, _) = await MonitorWithChannelAsync(m =>
        {
            m.Type = MonitorType.Ssl;
            (m.Url, m.Host, m.Port) = (null, "example.com", 443);
        });
        var job = CheckJob.From(monitor);
        var expiresAt = engine.Time.Now.AddDays(20).AddHours(1);
        var result = Passed with { CertificateExpiresAt = expiresAt };

        await ProcessAsync(job, result);
        await DispatchAsync();
        await ProcessAsync(job, result);
        await DispatchAsync();

        var sent = engine.Sender.Sent.Single().Message;
        sent.Event.Should().Be(AlertEvent.SslExpiring);
        sent.Certificate.Should().Be(new AlertCertificate(expiresAt, 20));
        sent.Monitor.Target.Should().Be("example.com:443");
        (await LogAsync()).Single().Type.Should().Be(AlertType.SslWarning);
    }

    [Fact]
    public async Task Reminders_come_hourly_while_down_and_stop_on_recovery()
    {
        var (monitor, _) = await MonitorWithChannelAsync();
        var quiet = await LinkAsync(monitor, c => c.SendReminders = false);
        var job = await GoDownAsync(monitor);
        await DispatchAsync();
        var start = engine.Time.Now;

        async Task<int> RemindAtAsync(int minutes)
        {
            engine.Time.Now = start.AddMinutes(minutes);
            return await RemindAsync();
        }

        (await RemindAtAsync(59)).Should().Be(0);
        (await RemindAtAsync(60)).Should().Be(1);
        (await RemindAtAsync(61)).Should().Be(0);
        await DispatchAsync();
        (await RemindAtAsync(119)).Should().Be(0);
        (await RemindAtAsync(120)).Should().Be(1);
        await DispatchAsync();
        await ProcessAsync(job, Passed);
        (await RemindAtAsync(500)).Should().Be(0);

        var reminders = (await QueueAsync()).Where(d => d.Kind == DeliveryKind.Reminder).ToList();
        reminders.Should().HaveCount(2).And.NotContain(d => d.ChannelId == quiet.Id);
        engine.Sender.Sent.Count(s => s.Message.Event == AlertEvent.StillDown).Should().Be(2);
        // alert_log has only the spec's types, so reminders show as down alerts.
        (await LogAsync()).Count(l => l.Type == AlertType.Down).Should().Be(4);
    }

    [Fact]
    public async Task A_paused_monitor_gets_no_reminders_or_pending_alerts()
    {
        var (monitor, _) = await MonitorWithChannelAsync();
        await GoDownAsync(monitor);
        await engine.WithDbAsync(db => db.Monitors.IgnoreQueryFilters().Where(m => m.Id == monitor.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Status, MonitorStatus.Paused)));
        engine.Time.Now = engine.Time.Now.AddHours(2);

        (await RemindAsync()).Should().Be(0);
        await DispatchAsync();

        engine.Sender.Sent.Should().BeEmpty();
        (await QueueAsync()).Single().Status.Should().Be(DeliveryStatus.Cancelled);
        (await LogAsync()).Should().BeEmpty("nothing was attempted");
    }

    [Fact]
    public async Task A_claimed_alert_is_not_claimed_again_until_its_lease_runs_out()
    {
        var (monitor, channel) = await MonitorWithChannelAsync();
        await EnqueueAsync(Delivery(monitor, channel));

        (await ClaimAsync()).Should().HaveCount(1);
        engine.Time.Now = engine.Time.Now.Add(Lease).AddSeconds(-1);
        (await ClaimAsync()).Should().BeEmpty();
        engine.Time.Now = engine.Time.Now.AddSeconds(1);
        (await ClaimAsync()).Should().HaveCount(1, "the worker that took it is presumed dead");
    }

    [Fact]
    public async Task Several_workers_never_claim_the_same_alert()
    {
        for (var account = 0; account < 10; account++)
        {
            var (monitor, channel) = await MonitorWithChannelAsync();
            await EnqueueAsync([.. Enumerable.Range(0, 5).Select(i => Delivery(monitor, channel, $"k{i}"))]);
        }

        var claims = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => ClaimAsync(limit: 20, perAccount: 100)));

        claims.SelectMany(c => c.Select(d => d.Id)).Should().OnlyHaveUniqueItems().And.NotBeEmpty();
    }

    [Fact]
    public async Task One_accounts_backlog_cannot_hold_all_the_sending_slots()
    {
        var (flooded, floodChannel) = await MonitorWithChannelAsync();
        await EnqueueAsync(
            [.. Enumerable.Range(0, 40).Select(i => Delivery(flooded, floodChannel, $"k{i}"))]);
        engine.Time.Now = engine.Time.Now.AddMinutes(1);
        var (modest, modestChannel) = await MonitorWithChannelAsync();
        await EnqueueAsync(Delivery(modest, modestChannel));

        // Room for three: the later, smaller account still gets one of them.
        var first = await ClaimAsync(limit: 3, perAccount: 5);
        first.Count(d => d.AccountId == modest.AccountId).Should().Be(1);

        // The flooded account already has two in flight, so it gets only three more.
        var second = await ClaimAsync(limit: 50, perAccount: 5);
        second.Should().HaveCount(3).And.OnlyContain(d => d.AccountId == flooded.AccountId);
        (await ClaimAsync(limit: 50, perAccount: 5)).Should().BeEmpty();
    }

    [Fact]
    public async Task Recording_an_attempt_for_a_deleted_delivery_does_nothing()
    {
        var (monitor, channel) = await MonitorWithChannelAsync();
        var delivery = Delivery(monitor, channel);
        await EnqueueAsync(delivery);
        await engine.WithDbAsync(db => db.Monitors.IgnoreQueryFilters()
            .Where(m => m.Id == monitor.Id).ExecuteDeleteAsync());
        (await QueueAsync()).Should().BeEmpty("deleting a monitor takes its queued alerts with it");

        await engine.WithScopeAsync<IAlertStore, int>(async store =>
        {
            await store.RecordAttemptAsync(
                delivery.Id, DeliveryStatus.Sent, 1, engine.Time.Now,
                new AlertLogEntry
                {
                    AccountId = monitor.AccountId, MonitorId = monitor.Id, ChannelId = channel.Id,
                    SentAt = engine.Time.Now, Success = true,
                },
                CancellationToken.None);
            return 0;
        });

        (await LogAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Old_finished_entries_are_purged_but_pending_ones_and_the_log_are_kept()
    {
        var (monitor, channel) = await MonitorWithChannelAsync();
        AlertDelivery Aged(string key, int daysOld, DeliveryStatus status)
        {
            var delivery = Delivery(monitor, channel, key);
            delivery.CreatedAt = engine.Time.Now.AddDays(-daysOld);
            delivery.Status = status;
            return delivery;
        }

        await EnqueueAsync(
            Aged("old sent", 91, DeliveryStatus.Sent),
            Aged("old failed", 91, DeliveryStatus.Failed),
            Aged("old pending", 91, DeliveryStatus.Pending),
            Aged("recent sent", 89, DeliveryStatus.Sent));
        await engine.SaveAsync(new AlertLogEntry
        {
            AccountId = monitor.AccountId, MonitorId = monitor.Id, ChannelId = channel.Id,
            SentAt = engine.Time.Now.AddDays(-91), Success = true,
        });

        await engine.WithScopeAsync<RollupJob, int>(async job =>
        {
            await job.RunAsync(CancellationToken.None);
            return 0;
        });

        (await QueueAsync()).Select(d => d.DedupeKey).Should().BeEquivalentTo("old pending", "recent sent");
        (await LogAsync()).Should().HaveCount(1);
    }

    private async Task<(UptimeMonitor, AlertChannel)> MonitorWithChannelAsync(
        Action<UptimeMonitor>? change = null)
    {
        // Pro, so webhook channels are allowed.
        var monitor = await engine.AddMonitorAsync(await engine.AddAccountAsync(PlanTier.Pro), change);
        return (monitor, await LinkAsync(monitor));
    }

    private async Task<AlertChannel> LinkAsync(UptimeMonitor monitor, Action<AlertChannel>? change = null)
    {
        var channel = new AlertChannel
        {
            AccountId = monitor.AccountId,
            Type = AlertChannelType.Webhook,
            ConfigJson = engine.Protector.Protect(new ChannelConfig(Url: "https://hooks.test/x")),
        };
        change?.Invoke(channel);
        await engine.SaveAsync(channel);
        await engine.SaveAsync(new MonitorChannel
        {
            AccountId = monitor.AccountId, MonitorId = monitor.Id, ChannelId = channel.Id,
        });

        return channel;
    }

    private AlertDelivery Delivery(UptimeMonitor monitor, AlertChannel channel, string key = "key") => new()
    {
        AccountId = monitor.AccountId,
        MonitorId = monitor.Id,
        ChannelId = channel.Id,
        Kind = DeliveryKind.SslWarning,
        DedupeKey = key,
        NextAttemptAt = engine.Time.Now,
        CreatedAt = engine.Time.Now,
    };

    private async Task<CheckJob> GoDownAsync(UptimeMonitor monitor)
    {
        var job = CheckJob.From(monitor);
        await ProcessAsync(job, Failed);
        await ProcessAsync(job, Failed);
        return job;
    }

    private Task<CheckTransition> ProcessAsync(CheckJob job, CheckRunResult result) =>
        engine.WithScopeAsync<CheckResultProcessor, CheckTransition>(
            processor => processor.ProcessAsync(job, result, CancellationToken.None));

    private Task<int> EnqueueAsync(params AlertDelivery[] deliveries) =>
        engine.WithScopeAsync<IAlertStore, int>(
            store => store.EnqueueAsync(deliveries, CancellationToken.None));

    private Task<IReadOnlyList<AlertDelivery>> ClaimAsync(int limit = 50, int perAccount = 50) =>
        engine.WithScopeAsync<IAlertStore, IReadOnlyList<AlertDelivery>>(
            store => store.ClaimDueAsync(limit, perAccount, engine.Time.Now, Lease, CancellationToken.None));

    private Task<int> RemindAsync() => engine.WithScopeAsync<AlertPlanner, int>(
        planner => planner.QueueRemindersAsync(CancellationToken.None));

    /// <summary>One round of what the dispatcher does.</summary>
    private async Task<int> DispatchAsync()
    {
        var claimed = await ClaimAsync();
        foreach (var delivery in claimed)
        {
            await engine.WithScopeAsync<AlertDeliveryProcessor, int>(async processor =>
            {
                await processor.DeliverAsync(delivery, CancellationToken.None);
                return 0;
            });
        }

        return claimed.Count;
    }

    private Task<List<AlertDelivery>> QueueAsync() => engine.WithDbAsync(db => db.AlertQueue
        .IgnoreQueryFilters().AsNoTracking().OrderBy(d => d.CreatedAt).ToListAsync());

    private Task<List<AlertLogEntry>> LogAsync() => engine.WithDbAsync(db => db.AlertLog
        .IgnoreQueryFilters().AsNoTracking().OrderBy(l => l.SentAt).ThenBy(l => l.Id).ToListAsync());
}

using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

/// <summary>Reminder timing and SSL de-duplication, driven through the real planner.</summary>
public class AlertRuleTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 25, 8, 15, 0, TimeSpan.Zero);

    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Monitor = Guid.NewGuid();

    private readonly ManualTime _time = new(Start);
    private readonly MemoryAlertQueue _queue = new();

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 120)]
    [InlineData(3, 600)]
    [InlineData(4, null)]
    public void A_failed_send_is_retried_three_times(int failedAttempts, int? delaySeconds)
    {
        AlertRules.RetryDelay(failedAttempts)?.TotalSeconds.Should().Be(delaySeconds);
        (AlertRules.RetryDelay(failedAttempts) is null).Should().Be(delaySeconds is null);
    }

    [Theory]
    [InlineData(31, null)]
    [InlineData(30, 30)]
    [InlineData(15, 30)]
    [InlineData(14, 14)]
    [InlineData(8, 14)]
    [InlineData(7, 7)]
    [InlineData(2, 7)]
    [InlineData(1, 1)]
    [InlineData(0, 1)]
    [InlineData(-1, null)]
    public void Each_number_of_days_left_has_at_most_one_warning(int daysLeft, int? threshold)
    {
        AlertRules.SslThreshold(daysLeft).Should().Be(threshold);
    }

    [Theory]
    // Minutes since the outage began, and since the last alert about it.
    [InlineData(59, 59, false)]
    [InlineData(60, 60, true)]
    [InlineData(119, 59, false)]
    [InlineData(120, 60, true)]
    [InlineData(300, 10, false)]
    // Nothing was ever queued, for example for a channel added during the outage.
    [InlineData(59, null, false)]
    [InlineData(61, null, true)]
    public void A_reminder_is_due_an_hour_after_the_last_alert(int downFor, int? sinceLast, bool due)
    {
        var now = Start.AddMinutes(downFor);

        AlertRules.IsReminderDue(Start, sinceLast is { } minutes ? now.AddMinutes(-minutes) : null, now)
            .Should().Be(due);
    }

    [Theory]
    [InlineData(DeliveryKind.Down, AlertType.Down)]
    [InlineData(DeliveryKind.Reminder, AlertType.Down)]
    [InlineData(DeliveryKind.Up, AlertType.Up)]
    [InlineData(DeliveryKind.SslWarning, AlertType.SslWarning)]
    public void The_log_uses_the_types_in_the_spec(DeliveryKind kind, AlertType type)
    {
        AlertRules.LogType(kind).Should().Be(type);
    }

    [Fact]
    public async Task A_long_outage_gets_one_down_alert_then_one_reminder_an_hour()
    {
        var channel = _queue.Link(Monitor);
        var incident = Guid.NewGuid();
        await Planner.HandleAsync(
            new MonitorWentDown(Account, Monitor, incident, Start, "HTTP 503"), CancellationToken.None);
        _queue.OpenIncident(Account, Monitor, channel, incident, Start);

        // The dispatcher asks every 30 s, here for just over three hours.
        while (_time.GetUtcNow() < Start.AddMinutes(185))
        {
            _time.Advance(30);
            await Planner.QueueRemindersAsync(CancellationToken.None);
        }

        _queue.Items.Select(d => (d.Kind, (d.CreatedAt - Start).TotalMinutes)).Should().Equal(
            (DeliveryKind.Down, 0),
            (DeliveryKind.Reminder, 60),
            (DeliveryKind.Reminder, 120),
            (DeliveryKind.Reminder, 180));
        _queue.Items.Should().OnlyContain(d => d.IncidentId == incident && d.ChannelId == channel);
    }

    [Fact]
    public async Task Missed_reminders_are_not_sent_all_at_once()
    {
        var channel = _queue.Link(Monitor);
        _queue.OpenIncident(Account, Monitor, channel, Guid.NewGuid(), Start);

        // The worker was off for most of three hours.
        _time.Advance(170 * 60);
        await Planner.QueueRemindersAsync(CancellationToken.None);
        // The next whole hour of the outage is only ten minutes later.
        _time.Advance(10 * 60);
        await Planner.QueueRemindersAsync(CancellationToken.None);
        _queue.Items.Should().HaveCount(1);

        _time.Advance(50 * 60);
        await Planner.QueueRemindersAsync(CancellationToken.None);

        _queue.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task Each_ssl_warning_is_queued_once_per_channel_however_often_it_is_raised()
    {
        var first = _queue.Link(Monitor);
        var second = _queue.Link(Monitor);
        var expiresAt = Start.AddDays(30);

        // Two checks a day, from 40 days out until the certificate expires.
        for (var daysLeft = 30; daysLeft >= 0; daysLeft--)
        {
            for (var check = 0; check < 2; check++)
            {
                await RaiseSslAsync(expiresAt, daysLeft);
            }
        }

        foreach (var channel in new[] { first, second })
        {
            _queue.Items.Where(d => d.ChannelId == channel).Select(d => d.SslDaysLeft)
                .Should().Equal(30, 14, 7, 1);
        }

        _queue.Items.Should().OnlyContain(d =>
            d.Kind == DeliveryKind.SslWarning && d.IncidentId == null && d.SslExpiresAt == expiresAt);
    }

    [Fact]
    public async Task A_certificate_first_seen_late_gets_only_the_closest_warning()
    {
        _queue.Link(Monitor);
        var expiresAt = Start.AddDays(5);

        await RaiseSslAsync(expiresAt, 5);
        await RaiseSslAsync(expiresAt, 4);

        _queue.Items.Select(d => d.SslDaysLeft).Should().Equal(5);
    }

    [Fact]
    public async Task A_renewed_certificate_is_warned_about_again()
    {
        _queue.Link(Monitor);

        await RaiseSslAsync(Start.AddDays(7), 7);
        await RaiseSslAsync(Start.AddDays(97), 7);

        _queue.Items.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(31)]
    [InlineData(-1)]
    public async Task Nothing_is_queued_outside_the_warning_days(int daysLeft)
    {
        _queue.Link(Monitor);

        await RaiseSslAsync(Start.AddDays(daysLeft), daysLeft);

        _queue.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task One_incident_gets_one_down_and_one_recovery_alert()
    {
        _queue.Link(Monitor);
        var incident = Guid.NewGuid();
        var down = new MonitorWentDown(Account, Monitor, incident, Start, "HTTP 503");
        var up = new MonitorRecovered(Account, Monitor, incident, Start.AddMinutes(5), 300);

        foreach (var domainEvent in new IDomainEvent[] { down, down, up, up })
        {
            await Planner.HandleAsync(domainEvent, CancellationToken.None);
        }

        _queue.Items.Select(d => d.Kind).Should().Equal(DeliveryKind.Down, DeliveryKind.Up);
    }

    [Fact]
    public async Task Only_the_monitors_own_channels_are_alerted()
    {
        _queue.Link(Guid.NewGuid());

        await Planner.HandleAsync(
            new MonitorWentDown(Account, Monitor, Guid.NewGuid(), Start, "HTTP 503"), CancellationToken.None);

        _queue.Items.Should().BeEmpty();
    }

    private AlertPlanner Planner => new(_queue, _time);

    private Task RaiseSslAsync(DateTimeOffset expiresAt, int daysLeft) => Planner.HandleAsync(
        new SslExpiring(Account, Monitor, expiresAt, daysLeft), CancellationToken.None);

    /// <summary>The parts of the queue the planner uses, with the database's unique key.</summary>
    private sealed class MemoryAlertQueue : IAlertStore
    {
        private readonly List<(Guid Monitor, Guid Channel)> _links = [];
        private readonly List<ReminderCandidate> _incidents = [];

        public List<AlertDelivery> Items { get; } = [];

        public Guid Link(Guid monitorId)
        {
            var channel = Guid.NewGuid();
            _links.Add((monitorId, channel));
            return channel;
        }

        public void OpenIncident(
            Guid account, Guid monitor, Guid channel, Guid incident, DateTimeOffset startedAt) =>
            _incidents.Add(new ReminderCandidate(account, monitor, channel, incident, startedAt, null));

        public Task<IReadOnlyList<Guid>> LinkedChannelsAsync(Guid monitorId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Guid>>(
                [.. _links.Where(l => l.Monitor == monitorId).Select(l => l.Channel)]);

        public Task<int> EnqueueAsync(
            IReadOnlyCollection<AlertDelivery> deliveries, CancellationToken cancellationToken)
        {
            var added = deliveries
                .Where(d => !Items.Any(i => i.ChannelId == d.ChannelId && i.DedupeKey == d.DedupeKey))
                .ToList();
            Items.AddRange(added);
            return Task.FromResult(added.Count);
        }

        public Task<IReadOnlyList<ReminderCandidate>> ReminderCandidatesAsync(
            DateTimeOffset startedBefore, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReminderCandidate>>(
            [
                .. _incidents.Where(i => i.IncidentStartedAt <= startedBefore).Select(i => i with
                {
                    LastAlertAt = Items
                        .Where(d => d.IncidentId == i.IncidentId && d.ChannelId == i.ChannelId)
                        .Max(d => (DateTimeOffset?)d.CreatedAt),
                }),
            ]);

        public Task<IReadOnlyList<AlertDelivery>> ClaimDueAsync(
            int limit, int perAccount, DateTimeOffset now, TimeSpan lease, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DeliveryContext?> LoadContextAsync(
            AlertDelivery delivery, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task CancelAsync(Guid deliveryId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task RecordAttemptAsync(
            Guid deliveryId, DeliveryStatus status, int attempts, DateTimeOffset nextAttemptAt, AlertLogEntry log,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

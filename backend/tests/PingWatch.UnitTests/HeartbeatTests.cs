using PingWatch.Application.Alerts;
using PingWatch.Application.Monitors;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

public class HeartbeatTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly MonitorRequest Request = new("Backup", MonitorType.Heartbeat);

    private static UptimeMonitor Heartbeat(Action<UptimeMonitor>? change = null)
    {
        var monitor = new UptimeMonitor
        {
            Name = "Backup", Type = MonitorType.Heartbeat, IntervalSec = 3_600, GraceSec = 300,
        };
        change?.Invoke(monitor);
        return monitor;
    }

    [Fact]
    public void A_success_is_a_ping_and_sets_the_next_deadline()
    {
        var monitor = Heartbeat();

        monitor.RecordCheck(isUp: true, Now);

        monitor.Status.Should().Be(MonitorStatus.Up);
        monitor.LastPingAt.Should().Be(Now);
        monitor.NextCheckAt.Should().Be(Now.AddSeconds(3_900));
    }

    [Fact]
    public void A_miss_does_not_count_as_a_ping()
    {
        var monitor = Heartbeat();
        monitor.RecordCheck(isUp: true, Now);
        var later = Now.AddSeconds(3_900);

        monitor.RecordCheck(isUp: false, later).Should().Be(CheckTransition.RetryScheduled);
        monitor.RecordCheck(isUp: false, later.AddSeconds(20)).Should().Be(CheckTransition.WentDown);

        monitor.LastPingAt.Should().Be(Now);
    }

    [Theory]
    [InlineData(3_899, false)]
    [InlineData(3_900, true)]
    [InlineData(90_000, true)]
    public void A_ping_is_overdue_after_the_period_and_the_grace(int secondsAfter, bool overdue)
    {
        var monitor = Heartbeat(m => m.LastPingAt = Now);

        monitor.IsPingOverdue(Now.AddSeconds(secondsAfter)).Should().Be(overdue);
    }

    [Fact]
    public void A_monitor_that_was_never_pinged_is_never_overdue() =>
        Heartbeat().IsPingOverdue(Now.AddYears(1)).Should().BeFalse();

    [Fact]
    public void Resuming_gives_the_job_a_full_period()
    {
        var monitor = Heartbeat(m => m.LastPingAt = Now.AddDays(-7));
        monitor.Pause();

        monitor.Resume(Now);

        monitor.NextCheckAt.Should().Be(Now.AddSeconds(3_900));
    }

    [Fact]
    public void Resuming_any_other_type_checks_it_now()
    {
        var monitor = Heartbeat(m => m.Type = MonitorType.Http);
        monitor.Pause();

        monitor.Resume(Now);

        monitor.NextCheckAt.Should().Be(Now);
    }

    [Fact]
    public void Tokens_are_long_safe_in_an_address_and_different_each_time()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => HeartbeatRules.NewToken()).ToList();

        tokens.Should().OnlyHaveUniqueItems();
        tokens.Should().OnlyContain(t => t.Length == 32 && t.All(char.IsAsciiHexDigitLower));
    }

    [Fact]
    public void A_name_and_a_type_are_enough() =>
        InvalidFields(Request).Should().BeEmpty();

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(86_401, true)]
    [InlineData(2_592_000, true)]
    [InlineData(2_592_001, false)]
    public void The_period_is_between_a_minute_and_30_days(int seconds, bool valid) =>
        InvalidFields(Request with { IntervalSec = seconds }, PlanTier.Pro)
            .Should().BeEquivalentTo(valid ? [] : new[] { "IntervalSec" });

    [Theory]
    [InlineData(59, false)]
    [InlineData(60, true)]
    [InlineData(86_400, true)]
    [InlineData(86_401, false)]
    public void The_grace_time_is_between_a_minute_and_a_day(int seconds, bool valid) =>
        InvalidFields(Request with { GraceSec = seconds })
            .Should().BeEquivalentTo(valid ? [] : new[] { "GraceSec" });

    [Fact]
    public void The_plans_minimum_interval_applies_to_the_period()
    {
        var result = new MonitorValidator(Plans.Free).Validate(Request with { IntervalSec = 60 });

        result.Errors.Should().ContainSingle().Which.ErrorCode.Should().Be(PlanLimitException.Code);
    }

    [Theory]
    [InlineData(60, "1 minute")]
    [InlineData(90, "90 seconds")]
    [InlineData(300, "5 minutes")]
    [InlineData(3_600, "1 hour")]
    [InlineData(5_400, "90 minutes")]
    [InlineData(43_200, "12 hours")]
    [InlineData(86_400, "1 day")]
    [InlineData(604_800, "7 days")]
    public void An_alert_describes_the_schedule_and_never_shows_the_address(int seconds, string expected)
    {
        var monitor = Heartbeat(m =>
        {
            m.IntervalSec = seconds;
            m.HeartbeatToken = HeartbeatRules.NewToken();
        });

        AlertText.Target(monitor).Should().Be($"Heartbeat, expected every {expected}");
    }

    private static IEnumerable<string> InvalidFields(MonitorRequest request, PlanTier plan = PlanTier.Free) =>
        new MonitorValidator(Plans.For(plan)).Validate(request).Errors.Select(e => e.PropertyName).Distinct();
}

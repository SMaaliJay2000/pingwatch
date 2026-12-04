using PingWatch.Application.Alerts;
using PingWatch.Application.Monitors;
using PingWatch.Domain;

namespace PingWatch.UnitTests;

public class HeartbeatScheduleTests
{
    private static readonly TimeZoneInfo Utc = TimeZoneInfo.Utc;
    private static readonly int[] Weekdays = [1, 2, 3, 4, 5];

    private static DateTimeOffset At(int year, int month, int day, int hour, int minute = 0, int second = 0) =>
        new(year, month, day, hour, minute, second, TimeSpan.Zero);

    private static int Minutes(int hour, int minute = 0) => hour * 60 + minute;

    private static TimeZoneInfo Zone(string id) =>
        TimeZones.Find(id) ?? throw new InvalidOperationException($"{id} is unknown here.");

    // ---- the next slot

    [Fact]
    public void The_next_slot_is_later_today_when_it_has_not_passed()
    {
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 2, 10), Utc, HeartbeatSchedule.EveryDay, [Minutes(23, 30)]);

        slot.Should().Be(At(2026, 12, 2, 23, 30));
    }

    [Fact]
    public void The_next_slot_is_tomorrow_once_it_has_passed()
    {
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 2, 23, 31), Utc, HeartbeatSchedule.EveryDay, [Minutes(23, 30)]);

        slot.Should().Be(At(2026, 12, 3, 23, 30));
    }

    [Fact]
    public void A_slot_that_is_exactly_now_is_not_after_it()
    {
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 2, 23, 30), Utc, HeartbeatSchedule.EveryDay, [Minutes(23, 30)]);

        slot.Should().Be(At(2026, 12, 3, 23, 30));
    }

    [Fact]
    public void The_earliest_of_several_times_is_chosen_whatever_the_order()
    {
        int[] times = [Minutes(21), Minutes(9), Minutes(15)];

        HeartbeatSchedule.NextSlotAfter(At(2026, 12, 2, 10), Utc, HeartbeatSchedule.EveryDay, times)
            .Should().Be(At(2026, 12, 2, 15));
        HeartbeatSchedule.NextSlotAfter(At(2026, 12, 2, 22), Utc, HeartbeatSchedule.EveryDay, times)
            .Should().Be(At(2026, 12, 3, 9));
    }

    [Fact]
    public void Days_that_are_not_chosen_are_skipped()
    {
        var friday = At(2026, 12, 4, 10);
        friday.DayOfWeek.Should().Be(DayOfWeek.Friday);

        var slot = HeartbeatSchedule.NextSlotAfter(friday, Utc, Weekdays, [Minutes(9)]);

        slot.Should().Be(At(2026, 12, 7, 9));
        slot.DayOfWeek.Should().Be(DayOfWeek.Monday);
    }

    [Fact]
    public void One_day_a_week_is_found_a_week_ahead()
    {
        var slot = HeartbeatSchedule.NextSlotAfter(At(2026, 12, 2, 10), Utc, [3], [Minutes(9)]);

        slot.Should().Be(At(2026, 12, 9, 9));
    }

    [Fact]
    public void The_time_is_the_clock_in_the_zone_not_in_utc()
    {
        // Colombo is five and a half hours ahead of UTC all year.
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 2, 10), Zone("Asia/Colombo"), HeartbeatSchedule.EveryDay, [Minutes(23, 30)]);

        slot.Should().Be(At(2026, 12, 2, 18));
    }

    [Fact]
    public void A_slot_is_given_in_utc_because_the_database_stores_nothing_else()
    {
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 2, 10), Zone("Asia/Colombo"), HeartbeatSchedule.EveryDay, [Minutes(23, 30)]);

        slot.Offset.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public void The_day_is_the_day_in_the_zone()
    {
        // 20:00 UTC on a Friday is already 01:30 on Saturday in Colombo.
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 12, 4, 20), Zone("Asia/Colombo"), Weekdays, [Minutes(9)]);

        slot.Should().Be(At(2026, 12, 7, 3, 30));
    }

    [Fact]
    public void A_time_the_clocks_skip_is_taken_as_the_moment_they_resume()
    {
        // New York, 8 March 2026: 02:00 became 03:00, so 02:30 never happened.
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 3, 8, 5), Zone("America/New_York"), HeartbeatSchedule.EveryDay, [Minutes(2, 30)]);

        slot.Should().Be(At(2026, 3, 8, 7));
    }

    [Fact]
    public void A_time_the_clocks_repeat_is_taken_as_the_first_time()
    {
        // New York, 1 November 2026: 01:30 happened at 05:30 UTC and again at 06:30 UTC.
        var slot = HeartbeatSchedule.NextSlotAfter(
            At(2026, 11, 1, 4), Zone("America/New_York"), HeartbeatSchedule.EveryDay, [Minutes(1, 30)]);

        slot.Should().Be(At(2026, 11, 1, 5, 30));
    }

    [Fact]
    public void The_same_clock_time_is_an_hour_earlier_in_utc_in_summer()
    {
        var zone = Zone("America/New_York");

        HeartbeatSchedule.NextSlotAfter(At(2026, 1, 15, 0), zone, HeartbeatSchedule.EveryDay, [Minutes(9)])
            .Should().Be(At(2026, 1, 15, 14));
        HeartbeatSchedule.NextSlotAfter(At(2026, 7, 15, 0), zone, HeartbeatSchedule.EveryDay, [Minutes(9)])
            .Should().Be(At(2026, 7, 15, 13));
    }

    [Fact]
    public void A_schedule_with_no_days_or_no_times_is_refused()
    {
        var now = At(2026, 12, 2, 10);

        FluentActions.Invoking(() => HeartbeatSchedule.NextSlotAfter(now, Utc, [], [Minutes(9)]))
            .Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => HeartbeatSchedule.NextSlotAfter(now, Utc, HeartbeatSchedule.EveryDay, []))
            .Should().Throw<ArgumentException>();
    }

    // ---- times as text

    [Theory]
    [InlineData("00:00", 0)]
    [InlineData("09:05", 545)]
    [InlineData("23:30", 1_410)]
    [InlineData("23:59", 1_439)]
    public void A_time_is_read_as_minutes_after_midnight(string text, int minutes)
    {
        HeartbeatSchedule.TryParseTime(text, out var parsed).Should().BeTrue();

        parsed.Should().Be(minutes);
        HeartbeatSchedule.FormatTime(minutes).Should().Be(text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("9:05")]
    [InlineData("24:00")]
    [InlineData("12:60")]
    [InlineData("12-30")]
    [InlineData("12:3a")]
    [InlineData("-1:30")]
    [InlineData("+1:30")]
    [InlineData("12:30:00")]
    public void Anything_but_hours_and_minutes_is_not_a_time(string? text) =>
        HeartbeatSchedule.TryParseTime(text, out _).Should().BeFalse();

    [Theory]
    [InlineData("Asia/Colombo", new[] { 0, 1, 2, 3, 4, 5, 6 }, new[] { 1_410 }, "at 23:30 every day (Asia/Colombo)")]
    [InlineData("UTC", new[] { 5, 4, 3, 2, 1 }, new[] { 540, 1_260 }, "at 09:00 and 21:00 on weekdays (UTC)")]
    [InlineData("UTC", new[] { 6, 1 }, new[] { 0 }, "at 00:00 on Mon, Sat (UTC)")]
    public void A_schedule_is_described_for_alerts(string zone, int[] days, int[] minutes, string expected) =>
        HeartbeatSchedule.Describe(zone, days, minutes).Should().Be(expected);

    // ---- the monitor

    private static readonly DateTimeOffset Created = At(2026, 12, 1, 12);

    private static UptimeMonitor AtSetTimes(Action<UptimeMonitor>? change = null)
    {
        var monitor = new UptimeMonitor
        {
            Name = "Backup",
            Type = MonitorType.Heartbeat,
            CreatedAt = Created,
            IntervalSec = 86_400,
            GraceSec = 900,
            ScheduleTimeZone = "UTC",
            ScheduleDays = [.. HeartbeatSchedule.EveryDay],
            ScheduleMinutes = [Minutes(23, 30)],
        };
        change?.Invoke(monitor);
        return monitor;
    }

    [Fact]
    public void A_job_at_set_times_is_waited_for_from_the_first_slot_with_no_ping_yet()
    {
        var monitor = AtSetTimes();

        monitor.ExpectPingAfter(Created);

        monitor.RunsAtSetTimes.Should().BeTrue();
        monitor.LastPingAt.Should().BeNull();
        monitor.ExpectingSince.Should().Be(Created);
        monitor.NextCheckAt.Should().Be(At(2026, 12, 1, 23, 45));
        monitor.PingDeadline.Should().Be(At(2026, 12, 1, 23, 45));
        monitor.IsPingOverdue(At(2026, 12, 1, 23, 44, 59)).Should().BeFalse();
        monitor.IsPingOverdue(At(2026, 12, 1, 23, 45)).Should().BeTrue();
    }

    [Theory]
    [InlineData(12, 0, 0, 1, 23, 45)]  // long before: tonight's slot is still to come
    [InlineData(23, 29, 30, 2, 23, 45)] // half a minute early counts for tonight's slot
    [InlineData(23, 30, 0, 2, 23, 45)]
    [InlineData(23, 40, 0, 2, 23, 45)]  // late, but inside the grace
    [InlineData(23, 50, 0, 2, 23, 45)]  // after the deadline (it recovers)
    public void A_ping_sets_the_deadline_for_the_next_slot(
        int hour, int minute, int second, int day, int deadlineHour, int deadlineMinute)
    {
        var monitor = AtSetTimes();
        var ping = At(2026, 12, 1, hour, minute, second);

        monitor.RecordCheck(isUp: true, ping);

        monitor.LastPingAt.Should().Be(ping);
        monitor.ExpectingSince.Should().Be(ping);
        monitor.NextCheckAt.Should().Be(At(2026, 12, day, deadlineHour, deadlineMinute));
        monitor.PingDeadline.Should().Be(monitor.NextCheckAt);
    }

    [Fact]
    public void A_ping_more_than_a_minute_early_leaves_the_slot_still_to_come()
    {
        var monitor = AtSetTimes();

        monitor.RecordCheck(isUp: true, At(2026, 12, 1, 23, 28));

        monitor.NextCheckAt.Should().Be(At(2026, 12, 1, 23, 45));
    }

    [Fact]
    public void A_miss_does_not_move_the_deadline_so_the_job_stays_late()
    {
        var monitor = AtSetTimes();
        monitor.ExpectPingAfter(Created);
        var late = At(2026, 12, 1, 23, 45);

        monitor.RecordCheck(isUp: false, late).Should().Be(CheckTransition.RetryScheduled);
        monitor.RecordCheck(isUp: false, late.AddSeconds(20)).Should().Be(CheckTransition.WentDown);

        monitor.ExpectingSince.Should().Be(Created);
        monitor.IsPingOverdue(late.AddDays(3)).Should().BeTrue();
    }

    [Fact]
    public void Resuming_waits_for_the_next_slot_not_one_that_passed_while_paused()
    {
        var monitor = AtSetTimes(m => m.ExpectingSince = Created);
        monitor.Pause();
        var resumed = At(2026, 12, 5, 8);

        monitor.Resume(resumed);

        monitor.ExpectingSince.Should().Be(resumed);
        monitor.NextCheckAt.Should().Be(At(2026, 12, 5, 23, 45));
        monitor.IsPingOverdue(At(2026, 12, 5, 9)).Should().BeFalse();
    }

    [Fact]
    public void A_job_that_runs_every_so_often_keeps_its_own_rules()
    {
        var monitor = AtSetTimes(m =>
        {
            m.ScheduleTimeZone = null;
            m.ScheduleDays = null;
            m.ScheduleMinutes = null;
            m.IntervalSec = 3_600;
        });

        monitor.RunsAtSetTimes.Should().BeFalse();
        monitor.PingDeadline.Should().BeNull("it is not waited for before its first ping");
        monitor.ExpectPingAfter(Created);
        monitor.ExpectingSince.Should().BeNull();
        monitor.NextCheckAt.Should().Be(Created.AddSeconds(3_600 + 900));
    }

    [Fact]
    public void Changing_any_part_of_the_schedule_changes_its_key()
    {
        var key = AtSetTimes().ScheduleKey();

        AtSetTimes().ScheduleKey().Should().Be(key);
        foreach (var change in new Action<UptimeMonitor>[]
        {
            m => m.GraceSec = 600,
            m => m.ScheduleTimeZone = "Asia/Colombo",
            m => m.ScheduleDays = [1, 2, 3],
            m => m.ScheduleMinutes = [Minutes(23, 31)],
            m => m.IntervalSec = 3_600,
        })
        {
            AtSetTimes(change).ScheduleKey().Should().NotBe(key);
        }
    }

    [Fact]
    public void A_zone_this_system_has_lost_falls_back_to_utc_rather_than_failing()
    {
        var monitor = AtSetTimes(m => m.ScheduleTimeZone = "Nowhere/Land");

        monitor.ExpectPingAfter(Created);

        monitor.NextCheckAt.Should().Be(At(2026, 12, 1, 23, 45));
    }

    // ---- the request

    private static readonly MonitorRequest Valid = new(
        "Backup", MonitorType.Heartbeat,
        ScheduleTimes: ["23:30"], ScheduleDays: [1, 2, 3, 4, 5], ScheduleTimeZone: "Asia/Colombo");

    private static string[] InvalidFields(MonitorRequest request) =>
        [.. new MonitorValidator(Plans.For(PlanTier.Free)).Validate(request).Errors
            .Select(error => error.PropertyName).Distinct()];

    [Fact]
    public void A_schedule_at_set_times_is_valid_on_every_plan()
    {
        foreach (var plan in Enum.GetValues<PlanTier>())
        {
            new MonitorValidator(Plans.For(plan)).Validate(Valid).IsValid.Should().BeTrue();
        }
    }

    [Fact]
    public void Days_may_be_left_out_and_mean_every_day() =>
        InvalidFields(Valid with { ScheduleDays = null }).Should().BeEmpty();

    [Fact]
    public void A_job_at_set_times_needs_no_interval_and_refuses_one() =>
        InvalidFields(Valid with { IntervalSec = 3_600 }).Should().Equal("IntervalSec");

    [Theory]
    [InlineData("25:00")]
    [InlineData("9:30")]
    [InlineData("noon")]
    public void A_time_must_be_hours_and_minutes(string time) =>
        InvalidFields(Valid with { ScheduleTimes = [time] }).Should().Equal("ScheduleTimes");

    [Fact]
    public void At_least_one_and_at_most_four_different_times_are_allowed()
    {
        InvalidFields(Valid with { ScheduleTimes = [] }).Should().Equal("ScheduleTimes");
        InvalidFields(Valid with { ScheduleTimes = ["01:00", "02:00", "03:00", "04:00"] }).Should().BeEmpty();
        InvalidFields(Valid with { ScheduleTimes = ["01:00", "02:00", "03:00", "04:00", "05:00"] })
            .Should().Equal("ScheduleTimes");
        InvalidFields(Valid with { ScheduleTimes = ["01:00", "01:00"] }).Should().Equal("ScheduleTimes");
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { 7 })]
    [InlineData(new[] { -1 })]
    [InlineData(new[] { 1, 1 })]
    [InlineData(new[] { 0, 1, 2, 3, 4, 5, 6, 0 })]
    public void Days_must_be_different_days_of_the_week(int[] days) =>
        InvalidFields(Valid with { ScheduleDays = days }).Should().Equal("ScheduleDays");

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("../etc/passwd")]
    [InlineData("Colombo")]
    public void The_zone_must_be_one_we_know(string? zone) =>
        InvalidFields(Valid with { ScheduleTimeZone = zone }).Should().Equal("ScheduleTimeZone");

    [Fact]
    public void The_grace_time_rules_still_apply_at_set_times() =>
        InvalidFields(Valid with { GraceSec = 30 }).Should().Equal("GraceSec");

    [Fact]
    public void Other_types_ignore_the_schedule_fields() =>
        InvalidFields(new MonitorRequest(
                "Site", MonitorType.Http, Url: "https://example.com",
                ScheduleTimes: ["99:99"], ScheduleTimeZone: "Nowhere"))
            .Should().BeEmpty();

    // ---- the alert text

    [Fact]
    public void An_alert_names_the_set_times_but_never_the_address()
    {
        var monitor = AtSetTimes(m =>
        {
            m.ScheduleTimeZone = "Asia/Colombo";
            m.HeartbeatToken = HeartbeatRules.NewToken();
        });

        var text = AlertText.Target(monitor);

        text.Should().Be("Heartbeat, expected at 23:30 every day (Asia/Colombo)");
        text.Should().NotContain(monitor.HeartbeatToken!);
    }
}

using System.Globalization;

namespace PingWatch.Domain;

/// <summary>
/// A heartbeat that is expected at set times of day, in the owner's time zone, rather than
/// every so often. Days are <see cref="DayOfWeek"/> numbers (Sunday is 0); times are minutes
/// after midnight.
/// </summary>
public static class HeartbeatSchedule
{
    public const int MaxTimes = 4;

    /// <summary>A ping this early still counts for the slot it is early for.</summary>
    public const int EarlySec = 60;

    // Longer than any stretch without a slot: a single day of the week, plus a DST change.
    private const int DaysToSearch = 9;

    public static readonly int[] EveryDay = [0, 1, 2, 3, 4, 5, 6];

    /// <summary>The first slot strictly after <paramref name="after"/>.</summary>
    public static DateTimeOffset NextSlotAfter(
        DateTimeOffset after, TimeZoneInfo zone, IReadOnlyCollection<int> days, IReadOnlyList<int> minutes)
    {
        var today = TimeZoneInfo.ConvertTime(after, zone).Date;

        for (var offset = 0; offset < DaysToSearch; offset++)
        {
            var date = today.AddDays(offset);
            if (!days.Contains((int)date.DayOfWeek))
            {
                continue;
            }

            foreach (var minute in minutes.Order())
            {
                var slot = At(date.AddMinutes(minute), zone);
                if (slot > after)
                {
                    return slot;
                }
            }
        }

        throw new ArgumentException("The schedule has no days or no times.");
    }

    // A time the clocks skip is taken as the moment they resume; a time they repeat, as the first one.
    private static DateTimeOffset At(DateTime local, TimeZoneInfo zone)
    {
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        var offset = zone.IsAmbiguousTime(local)
            ? zone.GetAmbiguousTimeOffsets(local).Max()
            : zone.GetUtcOffset(local);

        // In UTC, the only offset the database stores.
        return new DateTimeOffset(local, offset).ToUniversalTime();
    }

    public static bool TryParseTime(string? text, out int minutes)
    {
        minutes = 0;

        // Exactly "HH:mm", as a browser's time field gives it.
        if (text is not { Length: 5 } || text[2] != ':'
            || !int.TryParse(text.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(text.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var mins)
            || hours > 23 || mins > 59)
        {
            return false;
        }

        minutes = hours * 60 + mins;
        return true;
    }

    public static string FormatTime(int minutes) =>
        string.Create(CultureInfo.InvariantCulture, $"{minutes / 60:00}:{minutes % 60:00}");

    /// <summary>For alerts, such as "at 23:30 every day (Asia/Colombo)".</summary>
    public static string Describe(string zone, IReadOnlyCollection<int> days, IReadOnlyList<int> minutes)
    {
        var times = string.Join(" and ", minutes.Order().Select(FormatTime));
        var on = days.Count == 7
            ? "every day"
            : days.Order().SequenceEqual([1, 2, 3, 4, 5])
                ? "on weekdays"
                : "on " + string.Join(", ", days.Order().Select(
                    day => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedDayName((DayOfWeek)day)));

        return $"at {times} {on} ({zone})";
    }
}
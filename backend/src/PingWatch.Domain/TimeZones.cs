namespace PingWatch.Domain;

public static class TimeZones
{
    public const int MaxLength = 64;

    /// <summary>
    /// The zone for an IANA id such as Asia/Colombo, or null. Other names the system might
    /// know are refused, because browsers don't understand them. Windows names have no slash.
    /// </summary>
    public static TimeZoneInfo? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)
            || id.Length > MaxLength
            // No dots, so an id can't walk out of the system's time zone folder.
            || !id.All(c => char.IsAsciiLetterOrDigit(c) || c is '/' or '_' or '-' or '+')
            || (id != "UTC" && !id.Contains('/'))
            // Copies of the zone database that Linux keeps beside the real one.
            || id.StartsWith("posix/", StringComparison.Ordinal)
            || id.StartsWith("right/", StringComparison.Ordinal))
        {
            return null;
        }

        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;
    }
}
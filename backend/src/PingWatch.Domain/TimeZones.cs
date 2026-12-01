using System.Collections.Frozen;

namespace PingWatch.Domain;

public static class TimeZones
{
    public const int MaxLength = 64;

    // Browsers still offer some zones under these older names. Ubuntu 24.04, for one, keeps
    // them in a separate package, tzdata-legacy, that may not be installed. Each has had the
    // same clock times as its current name since at least 1990.
    private static readonly FrozenDictionary<string, string> CurrentNames = new Dictionary<string, string>
    {
        ["Africa/Asmera"] = "Africa/Asmara",
        ["America/Buenos_Aires"] = "America/Argentina/Buenos_Aires",
        ["America/Catamarca"] = "America/Argentina/Catamarca",
        ["America/Cordoba"] = "America/Argentina/Cordoba",
        ["America/Godthab"] = "America/Nuuk",
        ["America/Indianapolis"] = "America/Indiana/Indianapolis",
        ["America/Jujuy"] = "America/Argentina/Jujuy",
        ["America/Louisville"] = "America/Kentucky/Louisville",
        ["America/Mendoza"] = "America/Argentina/Mendoza",
        ["Asia/Calcutta"] = "Asia/Kolkata",
        ["Asia/Katmandu"] = "Asia/Kathmandu",
        ["Asia/Rangoon"] = "Asia/Yangon",
        ["Asia/Saigon"] = "Asia/Ho_Chi_Minh",
        ["Atlantic/Faeroe"] = "Atlantic/Faroe",
        ["Europe/Kiev"] = "Europe/Kyiv",
        ["Europe/Uzhgorod"] = "Europe/Kyiv",
        ["Europe/Zaporozhye"] = "Europe/Kyiv",
        ["Pacific/Enderbury"] = "Pacific/Kanton",
        ["Pacific/Ponape"] = "Pacific/Pohnpei",
        ["Pacific/Truk"] = "Pacific/Chuuk",
    }.ToFrozenDictionary(StringComparer.Ordinal);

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

        return OnThisSystem(id)
            ?? (CurrentNames.TryGetValue(id, out var current) ? OnThisSystem(current) : null);
    }

    private static TimeZoneInfo? OnThisSystem(string id) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;
}
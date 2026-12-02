using System.Security.Cryptography;

namespace PingWatch.Domain;

public static class HeartbeatRules
{
    public const int MinPeriodSec = 60;
    public const int MaxPeriodSec = 30 * 86_400;
    public const int DefaultPeriodSec = 86_400;

    public const int MinGraceSec = 60;
    public const int MaxGraceSec = 86_400;
    public const int DefaultGraceSec = 300;

    public const int TokenLength = 32;

    public const string MissedPing = "No ping arrived in time.";

    /// <summary>128 random bits, so an address can't be guessed.</summary>
    public static string NewToken() => RandomNumberGenerator.GetHexString(TokenLength, lowercase: true);
}
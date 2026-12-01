using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace PingWatch.Infrastructure.Billing;

/// <summary>Checks the Paddle-Signature header: "ts=...;h1=...", where h1 signs "ts:body".</summary>
public static class PaddleSignature
{
    /// <summary>Room for clocks that disagree. A repeat inside it is caught by the event id.</summary>
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public static bool IsValid(string body, string? header, string secret, DateTimeOffset now)
    {
        string? timestamp = null;
        // More than one while Paddle is changing the secret.
        var signatures = new List<string>();

        foreach (var part in (header ?? "").Split(';'))
        {
            var pair = part.Split('=', 2);
            if (pair.Length != 2)
            {
                return false;
            }

            if (pair[0] == "ts")
            {
                timestamp = pair[1];
            }
            else if (pair[0] == "h1")
            {
                signatures.Add(pair[1]);
            }
        }

        if (!long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)
            || Math.Abs(now.ToUnixTimeSeconds() - seconds) > Tolerance.TotalSeconds)
        {
            return false;
        }

        var expected = Encoding.UTF8.GetBytes(Sign($"{timestamp}:{body}", secret));

        return signatures.Any(
            signature => CryptographicOperations.FixedTimeEquals(expected, Encoding.UTF8.GetBytes(signature)));
    }

    private static string Sign(string payload, string secret) => Convert.ToHexStringLower(
        HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(payload)));
}

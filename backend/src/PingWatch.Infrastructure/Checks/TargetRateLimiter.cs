using System.Net;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using PingWatch.Application.Checks;

namespace PingWatch.Infrastructure.Checks;

public sealed class CheckLimitOptions
{
    public const string Section = "CheckLimits";

    /// <summary>
    /// Checks per minute for one host, across all accounts. The scheduler spaces monitors
    /// to stay within it. Redirects within the host don't count again.
    /// </summary>
    public int PerHostPerMinute { get; set; } = 60;

    /// <summary>
    /// Checks per minute for one IP address, whatever names point at it. Higher than the
    /// host limit because shared hosts and CDNs serve many unrelated sites from one address.
    /// </summary>
    public int PerAddressPerMinute { get; set; } = 300;
}

/// <summary>What one check has already been counted against, so it counts each target once.</summary>
public sealed class CheckBudget
{
    public static readonly HttpRequestOptionsKey<CheckBudget> RequestKey = new("PingWatch.CheckBudget");

    private readonly HashSet<string> _counted = [];

    public void CountOnce(string target, Action acquire)
    {
        if (!_counted.Contains(target))
        {
            acquire();
            _counted.Add(target);
        }
    }
}

/// <summary>Stops checks being used to flood a target (SPEC section 10).</summary>
// ponytail: counts live in this process, so N workers allow N times the limit.
// Move them to Redis (SPEC phase 2) before running several workers.
public sealed class TargetRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<string> _hosts;
    private readonly PartitionedRateLimiter<string> _addresses;

    public TargetRateLimiter(IOptions<CheckLimitOptions> options)
    {
        _hosts = PerMinute(options.Value.PerHostPerMinute);
        _addresses = PerMinute(options.Value.PerAddressPerMinute);
    }

    /// <summary>
    /// The name a host is counted under. CheckStore's scheduling query groups monitors the same way.
    /// </summary>
    public static string HostKey(string host)
    {
        var key = host.TrimEnd('.').ToLowerInvariant();
        return key.StartsWith("www.", StringComparison.Ordinal) ? key[4..] : key;
    }

    /// <exception cref="TargetBusyException">The host has had its share for now.</exception>
    public void AcquireHost(string host) => Acquire(_hosts, HostKey(host));

    /// <exception cref="TargetBusyException">The address has had its share for now.</exception>
    public void AcquireAddress(IPAddress address) => Acquire(
        _addresses, (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString());

    public void Dispose()
    {
        _hosts.Dispose();
        _addresses.Dispose();
    }

    private static void Acquire(PartitionedRateLimiter<string> limiter, string key)
    {
        using var lease = limiter.AttemptAcquire(key);
        if (!lease.IsAcquired)
        {
            throw new TargetBusyException();
        }
    }

    // A sliding window, so a burst can't double the rate across a minute boundary.
    // Idle partitions are discarded by the limiter itself.
    private static PartitionedRateLimiter<string> PerMinute(int permits) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetSlidingWindowLimiter(
            key,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromMinutes(1),
                SegmentsPerWindow = 6,
                QueueLimit = 0,
            }));
}

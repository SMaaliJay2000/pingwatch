using System.Net.Sockets;

namespace PingWatch.Infrastructure.Checks;

/// <summary>
/// How check runners open connections: through the SSRF guard, then the per-target cap.
/// A redirect to another host or address is counted against that target too.
/// Alert delivery (M5) should use <see cref="SsrfGuard"/> directly: all accounts' Slack
/// alerts go to one host and must not share the check cap.
/// </summary>
public sealed class CheckConnector(SsrfGuard guard, TargetRateLimiter limiter)
{
    /// <param name="budget">Shared by all connections of one check.</param>
    public Task<Socket> ConnectAsync(
        string host, int port, CancellationToken cancellationToken, CheckBudget? budget = null)
    {
        budget ??= new CheckBudget();

        return guard.ConnectAsync(
            host,
            port,
            cancellationToken,
            // Only reached for permitted addresses, so a blocked target is reported as blocked.
            address =>
            {
                budget.CountOnce("host " + TargetRateLimiter.HostKey(host), () => limiter.AcquireHost(host));
                budget.CountOnce("ip " + address, () => limiter.AcquireAddress(address));
            });
    }
}

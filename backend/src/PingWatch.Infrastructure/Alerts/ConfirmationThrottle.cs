using System.Threading.RateLimiting;
using PingWatch.Application.Alerts;

namespace PingWatch.Infrastructure.Alerts;

// Confirmation emails go to people who haven't agreed to anything, so they are capped by who
// receives them (across all accounts) as well as by who asks.
// ponytail: counts live in this process. A restart resets them and each API instance counts
// separately; move them to the database or Redis before running several instances.
internal sealed class ConfirmationThrottle : IConfirmationThrottle, IDisposable
{
    private readonly PartitionedRateLimiter<string> _accounts = PerHour(10);
    private readonly PartitionedRateLimiter<string> _addresses = PerHour(3);

    public bool TryAcquire(Guid accountId, string email)
    {
        using var account = _accounts.AttemptAcquire(accountId.ToString());
        if (!account.IsAcquired)
        {
            return false;
        }

        using var address = _addresses.AttemptAcquire(email.ToLowerInvariant());
        return address.IsAcquired;
    }

    public void Dispose()
    {
        _accounts.Dispose();
        _addresses.Dispose();
    }

    private static PartitionedRateLimiter<string> PerHour(int permits) =>
        PartitionedRateLimiter.Create<string, string>(key => RateLimitPartition.GetFixedWindowLimiter(
            key,
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = permits,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
            }));
}
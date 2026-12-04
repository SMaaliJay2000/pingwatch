using System.Net;
using System.Net.Sockets;
using PingWatch.Application.StatusPages;

namespace PingWatch.Infrastructure.StatusPages;

/// <summary>
/// Looks the two names up and compares the addresses. That needs nothing but the system's resolver,
/// and it holds for a CNAME to PingWatch as well as for an A record with its address.
/// A name behind a proxy that hides its address, such as Cloudflare's orange cloud, won't match.
/// Only looks names up: nothing is ever sent to the address.
/// </summary>
internal sealed class CustomDomainDns(CustomDomainOptions options) : ICustomDomainDns
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public async Task<bool> PointsHereAsync(string domain, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Timeout);

        try
        {
            var theirs = await Dns.GetHostAddressesAsync(domain, timeout.Token);
            var ours = await Dns.GetHostAddressesAsync(options.AppHost, timeout.Token);

            return theirs.Intersect(ours).Any();
        }
        catch (SocketException)
        {
            // No such name, or the resolver didn't answer.
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
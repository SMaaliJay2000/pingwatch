using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;

namespace PingWatch.Infrastructure.Hosting;

public static class TrustedProxy
{
    /// <summary>The reverse proxy's IP address. Leave it unset when there is no proxy.</summary>
    public const string AddressSetting = "ReverseProxy:Address";

    /// <summary>
    /// Behind a proxy every request seems to come from the proxy, so all visitors would share
    /// one rate limit. Its X-Forwarded-For is believed, and nobody else's: otherwise a caller
    /// could name any address and get a fresh limit each time.
    /// </summary>
    public static IApplicationBuilder UseTrustedProxy(
        this IApplicationBuilder app, IConfiguration configuration)
    {
        if (configuration[AddressSetting] is not { Length: > 0 } setting)
        {
            return app;
        }

        if (!IPAddress.TryParse(setting, out var proxy))
        {
            throw new InvalidOperationException($"{AddressSetting} must be an IP address.");
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
            // Only the entry the proxy itself added.
            ForwardLimit = 1,
        };
        // The defaults trust the loopback address.
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(proxy);

        return app.UseForwardedHeaders(options);
    }
}
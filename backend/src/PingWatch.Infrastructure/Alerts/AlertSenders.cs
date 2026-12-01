using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using PingWatch.Application.Alerts;
using PingWatch.Application.Email;
using PingWatch.Domain;
using PingWatch.Infrastructure.Checks;

namespace PingWatch.Infrastructure.Alerts;

public static class AlertHttp
{
    public const string ClientName = "alerts";

    /// <summary>SPEC section 7.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // Users type these URLs, so alerts need the same SSRF protection as checks. They don't use
    // CheckConnector: all accounts' Slack alerts go to one host and mustn't share the check cap.
    public static SocketsHttpHandler CreateHandler(SsrfGuard guard) => new()
    {
        // A redirect counts as a failed delivery. Following it could send the payload elsewhere.
        AllowAutoRedirect = false,
        // With a proxy the guard would only see the proxy's address.
        UseProxy = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.Zero,
        MaxResponseDrainSize = 0,
        ActivityHeadersPropagator = null,
        ConnectCallback = async (context, cancellationToken) =>
        {
            var socket = await guard.ConnectAsync(
                context.DnsEndPoint.Host, context.DnsEndPoint.Port, cancellationToken);

            return new NetworkStream(socket, ownsSocket: true);
        },
    };

    internal static async Task PostJsonAsync(
        IHttpClientFactory clients, string url, byte[] body, string? signature,
        CancellationToken cancellationToken)
    {
        using var client = clients.CreateClient(ClientName);
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        request.Headers.UserAgent.ParseAdd("PingWatch/1.0");

        if (signature is not null)
        {
            request.Headers.Add(WebhookPayload.SignatureHeader, signature);
        }

        try
        {
            // The status is the answer. The body is never read, so it can't be large or leak.
            using var response = await client.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new AlertSendException($"The endpoint answered HTTP {(int)response.StatusCode}.");
            }
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AlertSendException($"Timed out after {Timeout.TotalSeconds:0} s.", exception);
        }
        catch (HttpRequestException exception)
        {
            throw new AlertSendException(CheckFailures.Describe(exception), exception);
        }
    }
}

internal sealed class WebhookAlertSender(IHttpClientFactory clients) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Webhook;

    public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken)
    {
        var body = WebhookPayload.Serialize(message);
        var signature = string.IsNullOrEmpty(config.Secret) ? null : WebhookPayload.Signature(config.Secret, body);

        return AlertHttp.PostJsonAsync(clients, config.Url!, body, signature, cancellationToken);
    }
}

internal sealed class SlackAlertSender(IHttpClientFactory clients) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Slack;

    public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken) =>
        AlertHttp.PostJsonAsync(clients, config.Url!, ChatPayload.Slack(message), null, cancellationToken);
}

internal sealed class DiscordAlertSender(IHttpClientFactory clients) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Discord;

    public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken) =>
        AlertHttp.PostJsonAsync(clients, config.Url!, ChatPayload.Discord(message), null, cancellationToken);
}

internal sealed class TeamsAlertSender(IHttpClientFactory clients) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Teams;

    public Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken) =>
        AlertHttp.PostJsonAsync(clients, config.Url!, ChatPayload.Teams(message), null, cancellationToken);
}

internal sealed class EmailAlertSender(IEmailSender email, ILogger<EmailAlertSender> logger) : IAlertSender
{
    public AlertChannelType Type => AlertChannelType.Email;

    public async Task SendAsync(ChannelConfig config, AlertMessage message, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(AlertHttp.Timeout);

        try
        {
            await email.SendAsync(
                new EmailMessage(
                    config.Email!, $"[PingWatch] {AlertText.Title(message)}", AlertText.Details(message)),
                timeout.Token);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // The mail server's own message may name internal hosts, so it is only logged.
            logger.LogWarning(exception, "An alert email could not be sent");
            throw new AlertSendException("The email could not be sent.", exception);
        }
    }
}
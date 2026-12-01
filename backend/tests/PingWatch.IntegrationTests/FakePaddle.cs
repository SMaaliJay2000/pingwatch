using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PingWatch.IntegrationTests;

/// <summary>
/// Stands in for Paddle's API, records what it is sent, and signs webhooks the way Paddle
/// does. No test ever reaches the real service.
/// </summary>
public sealed class FakePaddle
{
    public const string ApiKey = "test-api-key";
    public const string WebhookSecret = "test-webhook-secret";
    public const string StarterMonthly = "pri_starter_month";
    public const string StarterYearly = "pri_starter_year";
    public const string ProMonthly = "pri_pro_month";
    public const string ProYearly = "pri_pro_year";

    private readonly ConcurrentQueue<SentRequest> _requests = new();

    /// <summary>Set to make the next calls fail with this status.</summary>
    public HttpStatusCode? FailWith { get; set; }

    public IReadOnlyList<SentRequest> Requests => [.. _requests];

    public HttpMessageHandler CreateHandler() => new Handler(this);

    public static string Sign(string body, string secret = WebhookSecret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var hash = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}:{body}"));

        return $"ts={timestamp};h1={Convert.ToHexStringLower(hash)}";
    }

    public sealed record SentRequest(
        HttpMethod Method, string Url, string? Authorization, JsonElement Body);

    private sealed class Handler(FakePaddle paddle) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var url = request.RequestUri!.ToString();
            paddle._requests.Enqueue(new SentRequest(
                request.Method, url, request.Headers.Authorization?.ToString(),
                JsonDocument.Parse(body).RootElement.Clone()));

            if (paddle.FailWith is { } status)
            {
                return Reply(status, """{"error":{"code":"made_up","detail":"secret-detail"}}""");
            }

            var data = url switch
            {
                _ when url.EndsWith("/transactions") =>
                    $$$"""{"id":"txn_{{{Guid.NewGuid():N}}}","checkout":{"url":"https://pay.test/pay?_ptxn=txn_1"}}""",
                _ when url.EndsWith("/preview") =>
                    """{"update_summary":{"result":{"action":"charge","amount":"2000","currency_code":"USD"}}}""",
                _ when url.EndsWith("/portal-sessions") =>
                    """{"urls":{"general":{"overview":"https://portal.test/overview"}}}""",
                _ => "{}",
            };

            return Reply(HttpStatusCode.OK, $$"""{"data":{{data}}}""");
        }

        private static HttpResponseMessage Reply(HttpStatusCode status, string json) =>
            new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }
}

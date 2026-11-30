using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using PingWatch.Application.Billing;
using PingWatch.Domain;

namespace PingWatch.Infrastructure.Billing;

/// <summary>Paddle Billing over its REST API. Nothing is retried, so nothing is charged twice.</summary>
internal sealed class PaddleBillingProvider(
    IHttpClientFactory clients,
    PaddleOptions options,
    TimeProvider time,
    ILogger<PaddleBillingProvider> logger) : IBillingProvider
{
    public const string ClientName = "paddle";

    // The name our reference travels under in a transaction's and subscription's custom data.
    private const string AccountKey = "account";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public bool IsConfigured => options.IsConfigured;

    public (PlanTier Plan, BillingInterval Interval)? PlanFor(string priceId)
    {
        foreach (var price in options.Prices.All())
        {
            if (price.PriceId == priceId)
            {
                return (price.Plan, price.Interval);
            }
        }

        return null;
    }

    public async Task<CheckoutResponse> CreateCheckoutAsync(
        PlanTier plan, BillingInterval interval, string accountReference, string? customerId,
        CancellationToken cancellationToken)
    {
        // Without a customer, the checkout asks for their details.
        var data = await SendAsync(
            HttpMethod.Post,
            "transactions",
            new
            {
                Items = Items(plan, interval),
                CustomData = new Dictionary<string, string> { [AccountKey] = accountReference },
                CustomerId = customerId,
                CollectionMode = "automatic",
            },
            "Couldn't start the checkout. Try again in a moment.",
            cancellationToken);

        var url = data.TryGetProperty("checkout", out var checkout) && checkout.ValueKind == JsonValueKind.Object
            ? Text(checkout, "url")
            : null;

        if (url is null)
        {
            logger.LogError("Paddle returned no checkout link. Check the default payment link in Paddle.");
            throw new BillingException(BillingError.ProviderFailed, "Couldn't start the checkout.");
        }

        return new CheckoutResponse(url, Required(data, "id"));
    }

    public async Task<ChangePreviewResponse> PreviewChangeAsync(
        string subscriptionId, PlanTier plan, BillingInterval interval, CancellationToken cancellationToken)
    {
        var data = await SendAsync(
            HttpMethod.Patch,
            $"subscriptions/{Uri.EscapeDataString(subscriptionId)}/preview",
            Change(plan, interval),
            "Couldn't work out the price of that change. Try again in a moment.",
            cancellationToken);

        // Without Paddle's own figure there is nothing safe to show, so no guess is made.
        var result = data.GetProperty("update_summary").GetProperty("result");

        return new ChangePreviewResponse(
            Required(result, "action"),
            long.Parse(Required(result, "amount"), CultureInfo.InvariantCulture),
            Required(result, "currency_code"));
    }

    public Task ChangePlanAsync(
        string subscriptionId, PlanTier plan, BillingInterval interval, CancellationToken cancellationToken) =>
        SendAsync(
            HttpMethod.Patch,
            $"subscriptions/{Uri.EscapeDataString(subscriptionId)}",
            Change(plan, interval),
            "Paddle didn't accept the change, so your plan is the same. "
            + "If your card was declined, update it in Manage subscription.",
            cancellationToken,
            // A lost or failed reply doesn't say whether the card was charged.
            unknownOutcome: "We couldn't confirm the change. Check your plan in a minute before trying again.");

    public async Task<string> CreatePortalUrlAsync(
        string customerId, string? subscriptionId, CancellationToken cancellationToken)
    {
        var data = await SendAsync(
            HttpMethod.Post,
            $"customers/{Uri.EscapeDataString(customerId)}/portal-sessions",
            new { SubscriptionIds = subscriptionId is null ? null : new[] { subscriptionId } },
            "Couldn't open the subscription page. Try again in a moment.",
            cancellationToken);

        return Required(data.GetProperty("urls").GetProperty("general"), "overview");
    }

    public BillingWebhook? ReadWebhook(string body, string? signature)
    {
        if (!PaddleSignature.IsValid(body, signature, options.WebhookSecret!, time.GetUtcNow()))
        {
            return null;
        }

        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;
        var type = Required(root, "event_type");

        return new BillingWebhook(
            Required(root, "event_id"),
            type,
            root.GetProperty("occurred_at").GetDateTimeOffset().ToUniversalTime(),
            // Every subscription event carries the whole subscription, so one rule covers them all.
            type.StartsWith("subscription.", StringComparison.Ordinal)
                ? Subscription(root.GetProperty("data"))
                : null);
    }

    private static ProviderSubscription Subscription(JsonElement data)
    {
        var status = Required(data, "status") switch
        {
            "active" or "trialing" => SubscriptionStatus.Active,
            "past_due" => SubscriptionStatus.PastDue,
            "paused" => SubscriptionStatus.Paused,
            "canceled" => SubscriptionStatus.Cancelled,
            var other => throw new InvalidOperationException($"Unknown Paddle subscription status '{other}'."),
        };

        DateTimeOffset? endsAt = null;
        if (data.TryGetProperty("scheduled_change", out var scheduled)
            && scheduled.ValueKind == JsonValueKind.Object
            && Text(scheduled, "action") == "cancel")
        {
            endsAt = scheduled.GetProperty("effective_at").GetDateTimeOffset().ToUniversalTime();
        }

        var reference = data.TryGetProperty("custom_data", out var custom)
            && custom.ValueKind == JsonValueKind.Object
                ? Text(custom, AccountKey)
                : null;

        return new ProviderSubscription(
            Required(data, "id"),
            Required(data, "customer_id"),
            status,
            [.. data.GetProperty("items").EnumerateArray()
                .Select(item => Required(item.GetProperty("price"), "id"))],
            endsAt,
            reference);
    }

    private object[] Items(PlanTier plan, BillingInterval interval) =>
    [
        new
        {
            PriceId = options.Prices.All().Single(p => p.Plan == plan && p.Interval == interval).PriceId,
            Quantity = 1,
        },
    ];

    // The same for the preview and the change itself, so the price shown is the price charged.
    private object Change(PlanTier plan, BillingInterval interval) => new
    {
        Items = Items(plan, interval),
        ProrationBillingMode = "prorated_immediately",
        OnPaymentFailure = "prevent_change",
    };

    private async Task<JsonElement> SendAsync(
        HttpMethod method, string path, object body, string refused, CancellationToken cancellationToken,
        string? unknownOutcome = null)
    {
        using var request = new HttpRequestMessage(method, path)
        {
            Content = JsonContent.Create(body, body.GetType(), options: Json),
        };

        try
        {
            using var response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                using var document = JsonDocument.Parse(text);
                return document.RootElement.GetProperty("data").Clone();
            }

            // The code only: the detail can quote a customer's email.
            logger.LogError(
                "Paddle answered {Status} to {Method} {Path} with error {Code}",
                (int)response.StatusCode, method, path, ErrorCode(text));

            throw new BillingException(
                BillingError.ProviderFailed,
                (int)response.StatusCode >= 500 ? unknownOutcome ?? refused : refused);
        }
        catch (Exception exception) when (
            exception is HttpRequestException or TaskCanceledException or JsonException
            && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(exception, "No usable reply from Paddle to {Method} {Path}", method, path);
            throw new BillingException(BillingError.ProviderFailed, unknownOutcome ?? refused);
        }
    }

    private static string? ErrorCode(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error) ? Text(error, "code") : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Required(JsonElement element, string property) =>
        Text(element, property)
        ?? throw new InvalidOperationException($"Paddle sent no '{property}'.");
}

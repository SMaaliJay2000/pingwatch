using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

/// <summary>A pretend Paddle subscription, and the webhooks Paddle would send about it.</summary>
internal sealed record TestSubscription(string Id, string CustomerId, string? Reference)
{
    private static readonly DateTimeOffset Start = DateTimeOffset.UtcNow.AddDays(-1);

    public static TestSubscription New(string? reference = null) =>
        new($"sub_{Guid.NewGuid():N}", $"ctm_{Guid.NewGuid():N}", reference);

    /// <param name="minute">When it happened, as minutes after a fixed start.</param>
    public string Event(
        int minute,
        string status = "active",
        string price = FakePaddle.ProMonthly,
        string type = "subscription.updated",
        DateTimeOffset? cancelsAt = null,
        string? eventId = null) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["event_id"] = eventId ?? $"evt_{Guid.NewGuid():N}",
            ["event_type"] = type,
            ["occurred_at"] = Start.AddMinutes(minute),
            ["data"] = new Dictionary<string, object?>
            {
                ["id"] = Id,
                ["customer_id"] = CustomerId,
                ["status"] = status,
                ["items"] = new[] { new { price = new { id = price }, quantity = 1 } },
                ["scheduled_change"] = cancelsAt is null
                    ? null
                    : new Dictionary<string, object> { ["action"] = "cancel", ["effective_at"] = cancelsAt },
                ["custom_data"] = Reference is null
                    ? null
                    : new Dictionary<string, string> { ["account"] = Reference },
            },
        });
}

internal static class BillingTestHelpers
{
    public const string WebhookUrl = "/api/v1/billing/webhook";

    public static Task<HttpResponseMessage> DeliverAsync(
        this ApiFactory factory, string body, string? signature = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, WebhookUrl)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("Paddle-Signature", signature ?? FakePaddle.Sign(body));

        return factory.CreateApiClient().SendAsync(request);
    }

    public static async Task ShouldAcceptAsync(this ApiFactory factory, string body)
    {
        var response = await factory.DeliverAsync(body);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    public static object Choice(string plan = "pro", string interval = "monthly") => new { plan, interval };

    /// <summary>Starts a checkout and returns the account reference the API gave Paddle.</summary>
    public static async Task<string> CheckoutReferenceAsync(this ApiFactory factory, TestUser user)
    {
        var response = await user.Client.PostAsJsonAsync("/api/v1/billing/checkout", Choice());
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        var transactionId = (await response.JsonAsync()).String("transactionId");
        transactionId.Should().StartWith("txn_");

        return factory.Paddle.Requests.Last(r => r.Url.EndsWith("/transactions"))
            .Body.GetProperty("custom_data").String("account")!;
    }

    /// <summary>Goes through checkout and the first webhook, as a real purchase would.</summary>
    public static async Task<TestSubscription> SubscribeAsync(
        this ApiFactory factory, TestUser user, string price = FakePaddle.ProMonthly)
    {
        var subscription = TestSubscription.New(await factory.CheckoutReferenceAsync(user));
        await factory.ShouldAcceptAsync(
            subscription.Event(1, price: price, type: "subscription.created"));

        return subscription;
    }

    public static Task<Account> AccountAsync(this ApiFactory factory, Guid accountId) =>
        factory.WithDbAsync(db => db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(a => a.Id == accountId));

    public static Task<JsonElement> BillingAsync(this TestUser user) =>
        user.Client.GetJsonAsync("/api/v1/billing");
}

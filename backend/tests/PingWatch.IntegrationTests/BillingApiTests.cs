using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class BillingApiTests(ApiFactory factory)
{
    private const string Url = "/api/v1/billing";

    private int CallsTo(string part) => factory.Paddle.Requests.Count(r => r.Url.Contains(part));

    [Fact]
    public async Task A_free_account_can_subscribe_but_has_nothing_to_manage()
    {
        var user = await factory.NewUserAsync();

        var billing = await user.BillingAsync();

        billing.GetProperty("enabled").GetBoolean().Should().BeTrue();
        billing.String("plan").Should().Be("free");
        billing.String("status").Should().Be("none");
        billing.IsNull("interval").Should().BeTrue();
        billing.GetProperty("canSubscribe").GetBoolean().Should().BeTrue();
        billing.GetProperty("canChangePlan").GetBoolean().Should().BeFalse();
        billing.GetProperty("canManage").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [InlineData("starter", "monthly", FakePaddle.StarterMonthly)]
    [InlineData("starter", "yearly", FakePaddle.StarterYearly)]
    [InlineData("pro", "monthly", FakePaddle.ProMonthly)]
    [InlineData("pro", "yearly", FakePaddle.ProYearly)]
    public async Task Checkout_asks_Paddle_for_the_chosen_price(string plan, string interval, string price)
    {
        var user = await factory.NewUserAsync();

        var response = await user.Client.PostAsJsonAsync(
            $"{Url}/checkout", BillingTestHelpers.Choice(plan, interval));

        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
        (await response.JsonAsync()).String("url").Should().Be("https://pay.test/pay?_ptxn=txn_1");
        var sent = factory.Paddle.Requests[^1];
        sent.Method.Should().Be(HttpMethod.Post);
        sent.Url.Should().Be("https://sandbox-api.paddle.com/transactions");
        sent.Authorization.Should().Be($"Bearer {FakePaddle.ApiKey}");
        var item = sent.Body.Array("items").Single();
        item.String("price_id").Should().Be(price);
        item.Int("quantity").Should().Be(1);
        sent.Body.String("collection_mode").Should().Be("automatic");
        sent.Body.TryGetProperty("customer_id", out _).Should().BeFalse();
        sent.Body.GetProperty("custom_data").String("account")
            .Should().NotContain(user.AccountId.ToString("N"));
        // Starting a checkout pays for nothing yet.
        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Free);
    }

    [Theory]
    [InlineData("free", "monthly")]
    [InlineData(null, "monthly")]
    [InlineData("pro", null)]
    public async Task Only_a_paid_plan_with_a_billing_period_can_be_bought(string? plan, string? interval)
    {
        var user = await factory.NewUserAsync();

        var response = await user.Client.PostAsJsonAsync($"{Url}/checkout", new { plan, interval });

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_subscriber_cannot_buy_a_second_subscription()
    {
        var user = await factory.NewUserAsync();
        await factory.SubscribeAsync(user);
        var before = CallsTo("/transactions");

        var response = await user.Client.PostAsJsonAsync($"{Url}/checkout", BillingTestHelpers.Choice("starter"));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        CallsTo("/transactions").Should().Be(before);
    }

    [Fact]
    public async Task Someone_who_cancelled_buys_again_as_the_same_customer()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        await factory.ShouldAcceptAsync(subscription.Event(2, "canceled"));

        (await user.Client.PostAsJsonAsync($"{Url}/checkout", BillingTestHelpers.Choice()))
            .EnsureSuccessStatusCode();

        factory.Paddle.Requests[^1].Body.String("customer_id").Should().Be(subscription.CustomerId);
    }

    [Fact]
    public async Task A_change_is_priced_first_and_then_made_the_same_way()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user, FakePaddle.StarterMonthly);

        var preview = await user.Client.PostAsJsonAsync($"{Url}/change/preview", BillingTestHelpers.Choice());
        var change = await user.Client.PostAsJsonAsync($"{Url}/change", BillingTestHelpers.Choice());

        var price = await preview.JsonAsync();
        price.String("action").Should().Be("charge");
        price.GetProperty("amount").GetInt64().Should().Be(2000);
        price.String("currencyCode").Should().Be("USD");
        change.StatusCode.Should().Be(HttpStatusCode.Accepted);

        var sent = factory.Paddle.Requests.TakeLast(2).ToList();
        sent.Should().OnlyContain(r => r.Method == HttpMethod.Patch);
        sent[0].Url.Should().EndWith($"/subscriptions/{subscription.Id}/preview");
        sent[1].Url.Should().EndWith($"/subscriptions/{subscription.Id}");
        sent[0].Body.GetRawText().Should().Be(sent[1].Body.GetRawText());
        sent[1].Body.Array("items").Single().String("price_id").Should().Be(FakePaddle.ProMonthly);
        sent[1].Body.String("proration_billing_mode").Should().Be("prorated_immediately");
        sent[1].Body.String("on_payment_failure").Should().Be("prevent_change");
        // Only Paddle's webhook changes the plan.
        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Starter);
    }

    [Theory]
    [InlineData("past_due", false, "payment failed")]
    [InlineData("paused", false, "paused")]
    [InlineData("active", true, "set to cancel")]
    [InlineData("canceled", false, "no subscription")]
    public async Task A_subscription_that_is_not_in_good_standing_cannot_change(
        string status, bool cancelling, string reason)
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        await factory.ShouldAcceptAsync(subscription.Event(
            2, status, cancelsAt: cancelling ? DateTimeOffset.UtcNow.AddDays(3) : null));
        var before = CallsTo("/subscriptions/");

        foreach (var path in new[] { "change/preview", "change" })
        {
            var response = await user.Client.PostAsJsonAsync(
                $"{Url}/{path}", BillingTestHelpers.Choice("starter"));

            response.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await response.JsonAsync()).String("detail").Should().ContainEquivalentOf(reason);
        }

        CallsTo("/subscriptions/").Should().Be(before);
    }

    [Fact]
    public async Task The_current_plan_cannot_be_chosen_again()
    {
        var user = await factory.NewUserAsync();
        await factory.SubscribeAsync(user);

        var response = await user.Client.PostAsJsonAsync($"{Url}/change", BillingTestHelpers.Choice());

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        // The same plan billed yearly is a change.
        (await user.Client.PostAsJsonAsync($"{Url}/change", BillingTestHelpers.Choice("pro", "yearly")))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "your plan is the same")]
    [InlineData(HttpStatusCode.InternalServerError, "couldn't confirm")]
    public async Task A_failed_change_says_only_what_is_known(HttpStatusCode status, string expected)
    {
        var user = await factory.NewUserAsync();
        await factory.SubscribeAsync(user, FakePaddle.StarterMonthly);
        factory.Paddle.FailWith = status;

        try
        {
            var response = await user.Client.PostAsJsonAsync($"{Url}/change", BillingTestHelpers.Choice());

            response.StatusCode.Should().Be(HttpStatusCode.BadGateway);
            var problem = await response.JsonAsync();
            problem.String("detail").Should().ContainEquivalentOf(expected);
            problem.ToString().Should().NotContain("secret-detail");
        }
        finally
        {
            factory.Paddle.FailWith = null;
        }
    }

    [Fact]
    public async Task The_portal_opens_for_the_accounts_own_customer()
    {
        var user = await factory.NewUserAsync();
        (await user.Client.PostAsync($"{Url}/portal", null)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var subscription = await factory.SubscribeAsync(user);

        var response = await user.Client.PostAsync($"{Url}/portal", null);

        (await response.JsonAsync()).String("url").Should().Be("https://portal.test/overview");
        var sent = factory.Paddle.Requests[^1];
        sent.Url.Should().EndWith($"/customers/{subscription.CustomerId}/portal-sessions");
        sent.Body.Array("subscription_ids").Single().GetString().Should().Be(subscription.Id);
    }

    [Theory]
    [InlineData("GET", "")]
    [InlineData("POST", "/checkout")]
    [InlineData("POST", "/change")]
    [InlineData("POST", "/change/preview")]
    [InlineData("POST", "/portal")]
    public async Task Billing_needs_a_signed_in_user(string method, string path)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), Url + path);
        if (method == "POST")
        {
            request.Content = JsonContent.Create(BillingTestHelpers.Choice());
        }

        var response = await factory.CreateApiClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Without_billing_settings_the_app_works_and_billing_is_off()
    {
        var user = await factory.NewUserAsync();
        await using var without = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Paddle:ApiKey", "");
            builder.UseSetting("Paddle:WebhookSecret", "");
        });
        var client = without.CreateClient();
        client.BaseAddress = new Uri("https://localhost");
        client.DefaultRequestHeaders.Authorization = user.Client.DefaultRequestHeaders.Authorization;
        var body = TestSubscription.New().Event(1);

        var billing = await client.GetJsonAsync(Url);
        var checkout = await client.PostAsJsonAsync($"{Url}/checkout", BillingTestHelpers.Choice());
        var request = new HttpRequestMessage(HttpMethod.Post, BillingTestHelpers.WebhookUrl)
        {
            Content = new StringContent(body),
        };
        request.Headers.Add("Paddle-Signature", FakePaddle.Sign(body, ""));
        var webhook = await client.SendAsync(request);

        billing.GetProperty("enabled").GetBoolean().Should().BeFalse();
        billing.GetProperty("canSubscribe").GetBoolean().Should().BeFalse();
        checkout.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        webhook.StatusCode.Should().Be(
            HttpStatusCode.ServiceUnavailable, "an empty secret must never verify anything");
    }
}

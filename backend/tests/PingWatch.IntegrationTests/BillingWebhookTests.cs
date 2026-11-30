using System.Net;
using Microsoft.EntityFrameworkCore;
using PingWatch.Domain;

namespace PingWatch.IntegrationTests;

[Collection(ApiCollection.Name)]
public class BillingWebhookTests(ApiFactory factory)
{
    private Task<int> RecordedAsync(string eventId) =>
        factory.WithDbAsync(db => db.BillingEvents.CountAsync(e => e.Id == eventId));

    private static string NewEventId() => $"evt_{Guid.NewGuid():N}";

    [Fact]
    public async Task A_purchase_puts_the_account_on_the_plan()
    {
        var user = await factory.NewUserAsync();

        var subscription = await factory.SubscribeAsync(user, FakePaddle.StarterYearly);

        var account = await factory.AccountAsync(user.AccountId);
        account.Plan.Should().Be(PlanTier.Starter);
        account.SubscriptionStatus.Should().Be(SubscriptionStatus.Active);
        account.BillingSubscriptionId.Should().Be(subscription.Id);
        account.BillingCustomerId.Should().Be(subscription.CustomerId);

        var billing = await user.BillingAsync();
        billing.String("plan").Should().Be("starter");
        billing.String("status").Should().Be("active");
        billing.String("interval").Should().Be("yearly");
    }

    [Fact]
    public async Task Only_a_correctly_signed_body_is_believed()
    {
        var user = await factory.NewUserAsync();
        var subscription = TestSubscription.New(await factory.CheckoutReferenceAsync(user));
        var body = subscription.Event(1);

        string?[] signatures =
        [
            "",
            "nonsense",
            FakePaddle.Sign(body, "some-other-secret"),
            FakePaddle.Sign(subscription.Event(1, price: FakePaddle.StarterMonthly)),
            FakePaddle.Sign(body, at: DateTimeOffset.UtcNow.AddMinutes(-6)),
            FakePaddle.Sign(body).Replace("h1=", "h1=0"),
        ];

        foreach (var signature in signatures)
        {
            (await factory.DeliverAsync(body, signature)).StatusCode
                .Should().Be(HttpStatusCode.Unauthorized, signature);
        }

        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Free);
    }

    [Fact]
    public async Task While_the_secret_is_being_changed_either_signature_is_enough()
    {
        var user = await factory.NewUserAsync();
        var body = TestSubscription.New(await factory.CheckoutReferenceAsync(user)).Event(1);
        var old = FakePaddle.Sign(body, "the-old-secret");
        var current = FakePaddle.Sign(body);

        (await factory.DeliverAsync(body, $"{old};{current[(current.IndexOf(';') + 1)..]}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Pro);
    }

    [Fact]
    public async Task An_event_delivered_again_is_handled_once()
    {
        var user = await factory.NewUserAsync();
        var subscription = TestSubscription.New(await factory.CheckoutReferenceAsync(user));
        var eventId = NewEventId();
        var body = subscription.Event(1, eventId: eventId);

        var together = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => factory.DeliverAsync(body)));
        await factory.ShouldAcceptAsync(body);

        together.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.OK);
        (await RecordedAsync(eventId)).Should().Be(1);
    }

    [Fact]
    public async Task An_older_event_does_not_undo_a_newer_one()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);

        await factory.ShouldAcceptAsync(subscription.Event(10, "canceled"));
        // Both happened before the cancellation but arrive after it.
        await factory.ShouldAcceptAsync(subscription.Event(5, price: FakePaddle.ProYearly));
        await factory.ShouldAcceptAsync(subscription.Event(2, type: "subscription.activated"));

        var account = await factory.AccountAsync(user.AccountId);
        account.Plan.Should().Be(PlanTier.Free);
        account.SubscriptionStatus.Should().Be(SubscriptionStatus.Cancelled);
    }

    [Fact]
    public async Task A_cancellation_that_arrives_first_still_wins()
    {
        var user = await factory.NewUserAsync();
        var subscription = TestSubscription.New(await factory.CheckoutReferenceAsync(user));

        await factory.ShouldAcceptAsync(subscription.Event(10, "canceled"));
        await factory.ShouldAcceptAsync(subscription.Event(1, type: "subscription.created"));

        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Free);
    }

    [Theory]
    [InlineData("trialing", PlanTier.Pro, SubscriptionStatus.Active)]
    [InlineData("past_due", PlanTier.Pro, SubscriptionStatus.PastDue)]
    [InlineData("paused", PlanTier.Free, SubscriptionStatus.Paused)]
    [InlineData("canceled", PlanTier.Free, SubscriptionStatus.Cancelled)]
    public async Task Each_status_gives_the_right_plan(string status, PlanTier plan, SubscriptionStatus stored)
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);

        await factory.ShouldAcceptAsync(subscription.Event(2, status));

        var account = await factory.AccountAsync(user.AccountId);
        account.Plan.Should().Be(plan);
        account.SubscriptionStatus.Should().Be(stored);
    }

    [Fact]
    public async Task A_paused_subscription_has_no_billing_period_to_show()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);

        await factory.ShouldAcceptAsync(subscription.Event(2, "paused"));

        var billing = await user.BillingAsync();
        billing.String("plan").Should().Be("free");
        billing.IsNull("interval").Should().BeTrue("nothing is being billed");
        billing.GetProperty("canManage").GetBoolean().Should().BeTrue();
        billing.GetProperty("canSubscribe").GetBoolean().Should().BeFalse("resuming is the way back");
    }

    [Fact]
    public async Task A_scheduled_cancellation_keeps_the_plan_and_shows_when_it_ends()
    {
        var user = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(user);
        var ends = DateTimeOffset.UtcNow.AddDays(20);

        await factory.ShouldAcceptAsync(subscription.Event(2, cancelsAt: ends));

        var billing = await user.BillingAsync();
        billing.String("plan").Should().Be("pro");
        billing.GetProperty("endsAt").GetDateTimeOffset().Should().BeCloseTo(ends, TimeSpan.FromSeconds(1));
        billing.GetProperty("canChangePlan").GetBoolean().Should().BeFalse();

        // Changing their mind removes it.
        await factory.ShouldAcceptAsync(subscription.Event(3));
        (await user.BillingAsync()).IsNull("endsAt").Should().BeTrue();
    }

    [Fact]
    public async Task A_made_up_account_reference_attaches_nothing()
    {
        var victim = await factory.NewUserAsync(PlanTier.Pro);
        // Anyone can open a checkout with data of their choosing, such as a plain account id.
        var forged = TestSubscription.New(victim.AccountId.ToString("N"));

        await factory.ShouldAcceptAsync(forged.Event(1, "canceled"));
        await factory.ShouldAcceptAsync(forged.Event(2));

        var account = await factory.AccountAsync(victim.AccountId);
        account.Plan.Should().Be(PlanTier.Pro);
        account.BillingSubscriptionId.Should().BeNull();
    }

    [Fact]
    public async Task A_known_subscription_stays_with_its_account_whatever_it_carries()
    {
        var owner = await factory.NewUserAsync();
        var subscription = await factory.SubscribeAsync(owner);
        var other = await factory.NewUserAsync();
        var otherReference = await factory.CheckoutReferenceAsync(other);

        await factory.ShouldAcceptAsync((subscription with { Reference = otherReference }).Event(2, "canceled"));
        (await factory.AccountAsync(owner.AccountId)).Plan.Should().Be(PlanTier.Free);
        (await factory.AccountAsync(other.AccountId)).BillingSubscriptionId.Should().BeNull();
    }

    [Fact]
    public async Task A_second_live_subscription_is_refused_until_the_first_ends()
    {
        var user = await factory.NewUserAsync();
        var reference = await factory.CheckoutReferenceAsync(user);
        var first = TestSubscription.New(reference);
        var second = TestSubscription.New(reference);
        await factory.ShouldAcceptAsync(first.Event(1));
        var eventId = NewEventId();
        var secondStarts = second.Event(5, price: FakePaddle.StarterMonthly, eventId: eventId);

        (await factory.DeliverAsync(secondStarts)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await RecordedAsync(eventId)).Should().Be(0, "it must still count when it is sent again");
        (await factory.AccountAsync(user.AccountId)).BillingSubscriptionId.Should().Be(first.Id);

        await factory.ShouldAcceptAsync(first.Event(4, "canceled"));
        await factory.ShouldAcceptAsync(secondStarts);

        var account = await factory.AccountAsync(user.AccountId);
        account.BillingSubscriptionId.Should().Be(second.Id);
        account.Plan.Should().Be(PlanTier.Starter);

        // Late news about the first one changes nothing.
        await factory.ShouldAcceptAsync(first.Event(9, "canceled"));
        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Starter);
    }

    [Fact]
    public async Task A_price_we_do_not_know_is_kept_for_a_retry()
    {
        var user = await factory.NewUserAsync();
        var subscription = TestSubscription.New(await factory.CheckoutReferenceAsync(user));
        var eventId = NewEventId();

        var response = await factory.DeliverAsync(
            subscription.Event(1, price: "pri_not_ours", eventId: eventId));

        response.StatusCode.Should().Be(HttpStatusCode.InternalServerError);
        (await RecordedAsync(eventId)).Should().Be(0);
        (await factory.AccountAsync(user.AccountId)).Plan.Should().Be(PlanTier.Free);
    }

    [Fact]
    public async Task Events_about_other_things_or_unknown_accounts_are_accepted_and_ignored()
    {
        var transaction = """
            {"event_id":"evt_t","event_type":"transaction.completed",
             "occurred_at":"2026-01-01T00:00:00Z","data":{"id":"txn_1"}}
            """;

        await factory.ShouldAcceptAsync(transaction);
        await factory.ShouldAcceptAsync(TestSubscription.New().Event(1));
        (await RecordedAsync("evt_t")).Should().Be(0);
    }

    [Fact]
    public async Task Two_accounts_may_share_one_billing_customer()
    {
        var first = await factory.NewUserAsync();
        var second = await factory.NewUserAsync();
        var one = TestSubscription.New(await factory.CheckoutReferenceAsync(first));
        var two = TestSubscription.New(await factory.CheckoutReferenceAsync(second))
            with { CustomerId = one.CustomerId };

        await factory.ShouldAcceptAsync(one.Event(1));
        await factory.ShouldAcceptAsync(two.Event(1));

        (await factory.AccountAsync(second.AccountId)).Plan.Should().Be(PlanTier.Pro);
    }
}

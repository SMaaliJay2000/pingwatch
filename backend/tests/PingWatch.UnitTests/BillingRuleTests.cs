using PingWatch.Domain;
using PingWatch.Infrastructure.Billing;

namespace PingWatch.UnitTests;

public class BillingRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private static SubscriptionUpdate Update(
        string id, int minute, SubscriptionStatus status = SubscriptionStatus.Active,
        PlanTier plan = PlanTier.Pro) =>
        new(id, "ctm_1", status, plan, "pri_1", Now.AddMinutes(minute), null);

    private static Account NewAccount() => new() { Name = "Acme" };

    [Fact]
    public void An_account_follows_its_subscription_in_the_order_things_happened()
    {
        var account = NewAccount();

        account.ApplySubscription(Update("sub_a", 1)).Should().Be(SubscriptionOutcome.Applied);
        account.ApplySubscription(Update("sub_a", 5, SubscriptionStatus.PastDue))
            .Should().Be(SubscriptionOutcome.Applied);
        account.ApplySubscription(Update("sub_a", 3)).Should().Be(SubscriptionOutcome.Stale);
        // Two things can happen in the same instant.
        account.ApplySubscription(Update("sub_a", 5, SubscriptionStatus.PastDue))
            .Should().Be(SubscriptionOutcome.Applied);

        account.SubscriptionStatus.Should().Be(SubscriptionStatus.PastDue);
        account.Plan.Should().Be(PlanTier.Pro);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active, true)]
    [InlineData(SubscriptionStatus.PastDue, true)]
    [InlineData(SubscriptionStatus.Paused, true)]
    [InlineData(SubscriptionStatus.Cancelled, false)]
    public void A_live_subscription_cannot_be_replaced(SubscriptionStatus status, bool live)
    {
        var account = NewAccount();
        account.ApplySubscription(Update("sub_a", 1, status));

        account.HasLiveSubscription.Should().Be(live);
        account.ApplySubscription(Update("sub_b", 2, plan: PlanTier.Starter)).Should().Be(
            live ? SubscriptionOutcome.OtherSubscription : SubscriptionOutcome.Applied);
    }

    [Fact]
    public void Old_news_of_an_ended_subscription_cannot_come_back()
    {
        var account = NewAccount();
        account.ApplySubscription(Update("sub_a", 1));
        account.ApplySubscription(Update("sub_a", 10, SubscriptionStatus.Cancelled, PlanTier.Free));

        account.ApplySubscription(Update("sub_earlier", 5)).Should().Be(SubscriptionOutcome.Stale);

        account.Plan.Should().Be(PlanTier.Free);
        account.BillingSubscriptionId.Should().Be("sub_a");
    }

    [Fact]
    public void A_downgrade_pauses_the_newest_active_monitors()
    {
        var monitors = Enumerable.Range(0, 9)
            .Select(i => new UptimeMonitor
            {
                Name = $"{i}",
                CreatedAt = Now.AddDays(i),
                Status = i is 0 or 3 ? MonitorStatus.Paused : MonitorStatus.Up,
            })
            .Reverse()
            .ToList();

        Downgrade.MonitorsToPause(monitors, Plans.Free).Select(m => m.Name).Should().Equal("7", "8");
        Downgrade.MonitorsToPause(monitors, Plans.Starter).Should().BeEmpty();
    }

    [Theory]
    [InlineData("")]
    [InlineData("ts=;h1=abc")]
    [InlineData("h1=abc")]
    [InlineData("ts=1")]
    [InlineData("ts=-5;h1=abc")]
    [InlineData("ts=99999999999999999999;h1=abc")]
    [InlineData("ts=9223372036854775807;h1=abc")]
    [InlineData(";;;")]
    public void A_malformed_signature_header_is_refused(string header)
    {
        PaddleSignature.IsValid("{}", header, "secret", Now).Should().BeFalse();
    }

    [Fact]
    public void The_signature_covers_the_time_and_the_exact_body()
    {
        // HMAC-SHA256 of "1795000000:{"a":1}" with the key "secret", computed outside this code.
        const string header =
            "ts=1795000000;h1=aa1b010a0b3cfc3395b2dc8b2ce78c93cc1aa063dae791e888ee0ca894c4ddec";
        var at = DateTimeOffset.FromUnixTimeSeconds(1_795_000_000);

        PaddleSignature.IsValid("""{"a":1}""", header, "secret", at).Should().BeTrue();
        PaddleSignature.IsValid("""{"a": 1}""", header, "secret", at).Should().BeFalse();
        PaddleSignature.IsValid("""{"a":1}""", header, "Secret", at).Should().BeFalse();
        PaddleSignature.IsValid(
            """{"a":1}""", header.Replace("1795000000", "1795000001"), "secret", at).Should().BeFalse();
        PaddleSignature.IsValid("""{"a":1}""", header, "secret", at.AddMinutes(4)).Should().BeTrue();
        PaddleSignature.IsValid("""{"a":1}""", header, "secret", at.AddMinutes(6)).Should().BeFalse();
        PaddleSignature.IsValid("""{"a":1}""", header, "secret", at.AddMinutes(-6)).Should().BeFalse();
    }

    private static PaddleOptions CompleteOptions() => new()
    {
        Environment = "sandbox",
        ApiKey = "key",
        WebhookSecret = "secret",
        Prices = new PaddlePrices
        {
            StarterMonthly = "pri_1", StarterYearly = "pri_2", ProMonthly = "pri_3", ProYearly = "pri_4",
        },
    };

    [Fact]
    public void No_billing_settings_at_all_is_allowed()
    {
        var options = new PaddleOptions();

        options.Invoking(o => o.Validate()).Should().NotThrow();
        options.IsConfigured.Should().BeFalse();
    }

    [Theory]
    [InlineData("sandbox", "https://sandbox-api.paddle.com/")]
    [InlineData("production", "https://api.paddle.com/")]
    public void The_environment_picks_the_server(string environment, string url)
    {
        var options = CompleteOptions();
        options.Environment = environment;

        options.Invoking(o => o.Validate()).Should().NotThrow();
        options.ApiBaseUrl.ToString().Should().Be(url);
    }

    [Fact]
    public void Half_configured_billing_stops_the_app()
    {
        var onlyKey = new PaddleOptions { ApiKey = "key" };
        var noPrice = CompleteOptions();
        noPrice.Prices.ProYearly = null;
        var wrongEnvironment = CompleteOptions();
        wrongEnvironment.Environment = "live";
        var repeated = CompleteOptions();
        repeated.Prices.ProYearly = "pri_1";

        onlyKey.Invoking(o => o.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Paddle:WebhookSecret*");
        noPrice.Invoking(o => o.Validate()).Should().Throw<InvalidOperationException>()
            .WithMessage("*Paddle:Prices:ProYearly*");
        wrongEnvironment.Invoking(o => o.Validate()).Should().Throw<InvalidOperationException>();
        repeated.Invoking(o => o.Validate()).Should().Throw<InvalidOperationException>();
    }
}

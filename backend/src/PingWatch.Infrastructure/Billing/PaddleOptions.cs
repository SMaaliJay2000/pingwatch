using PingWatch.Domain;

namespace PingWatch.Infrastructure.Billing;

/// <summary>The "Paddle" settings. The key and secret come from the environment, never from git.</summary>
public sealed class PaddleOptions
{
    public const string Section = "Paddle";

    /// <summary>"sandbox" for test payments, "production" for real ones.</summary>
    public string? Environment { get; set; }

    public string? ApiKey { get; set; }

    /// <summary>The secret key of the webhook (notification) destination.</summary>
    public string? WebhookSecret { get; set; }

    public PaddlePrices Prices { get; set; } = new();

    /// <summary>Without a key or secret, billing is switched off and the rest of the app works.</summary>
    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) || !string.IsNullOrWhiteSpace(WebhookSecret);

    public Uri ApiBaseUrl => new(Environment == "production"
        ? "https://api.paddle.com/"
        : "https://sandbox-api.paddle.com/");

    /// <summary>Half a setup would take money it can't act on, so it stops the app from starting.</summary>
    public void Validate()
    {
        if (!IsConfigured)
        {
            return;
        }

        var missing = new List<string>();
        Require(ApiKey, nameof(ApiKey));
        Require(WebhookSecret, nameof(WebhookSecret));
        Require(Prices.StarterMonthly, "Prices:StarterMonthly");
        Require(Prices.StarterYearly, "Prices:StarterYearly");
        Require(Prices.ProMonthly, "Prices:ProMonthly");
        Require(Prices.ProYearly, "Prices:ProYearly");

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Paddle is partly configured. Also set: {string.Join(", ", missing.Select(m => $"{Section}:{m}"))}.");
        }

        if (Environment is not ("sandbox" or "production"))
        {
            throw new InvalidOperationException($"{Section}:Environment must be sandbox or production.");
        }

        if (Prices.All().Select(p => p.PriceId).Distinct().Count() != 4)
        {
            throw new InvalidOperationException($"{Section}:Prices must be four different price ids.");
        }

        void Require(string? value, string name)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                missing.Add(name);
            }
        }
    }
}

public sealed class PaddlePrices
{
    public string? StarterMonthly { get; set; }
    public string? StarterYearly { get; set; }
    public string? ProMonthly { get; set; }
    public string? ProYearly { get; set; }

    public IEnumerable<(string? PriceId, PlanTier Plan, BillingInterval Interval)> All() =>
    [
        (StarterMonthly, PlanTier.Starter, BillingInterval.Monthly),
        (StarterYearly, PlanTier.Starter, BillingInterval.Yearly),
        (ProMonthly, PlanTier.Pro, BillingInterval.Monthly),
        (ProYearly, PlanTier.Pro, BillingInterval.Yearly),
    ];
}

using FluentValidation;
using PingWatch.Domain;

namespace PingWatch.Application.Billing;

/// <summary>A paid plan and how often it is billed.</summary>
public sealed record PlanChoice(PlanTier? Plan, BillingInterval? Interval);

/// <param name="Enabled">False when this server has no billing provider set up.</param>
/// <param name="CanSubscribe">No subscription yet, so a checkout can start one.</param>
/// <param name="CanChangePlan">There is a subscription in good standing to move to another plan.</param>
/// <param name="CanManage">The provider's customer portal can be opened.</param>
public sealed record BillingResponse(
    bool Enabled,
    PlanTier Plan,
    SubscriptionStatus Status,
    BillingInterval? Interval,
    DateTimeOffset? EndsAt,
    bool CanSubscribe,
    bool CanChangePlan,
    bool CanManage);

/// <summary>
/// <paramref name="Url"/> is the provider's payment link. <paramref name="TransactionId"/>
/// lets the web app open the same checkout without leaving the page.
/// </summary>
public sealed record CheckoutResponse(string Url, string TransactionId);

/// <summary>What changing plan would cost now. <paramref name="Action"/> is "charge" or "credit".</summary>
/// <param name="Amount">In the currency's smallest unit, such as cents.</param>
public sealed record ChangePreviewResponse(string Action, long Amount, string CurrencyCode);

public sealed record PortalResponse(string Url);

public sealed class PlanChoiceValidator : AbstractValidator<PlanChoice>
{
    public static PlanChoiceValidator Instance { get; } = new();

    private PlanChoiceValidator()
    {
        RuleFor(x => x.Plan)
            .Must(plan => plan is PlanTier.Starter or PlanTier.Pro)
            .WithMessage("Choose the starter or pro plan.");
        RuleFor(x => x.Interval).NotNull().IsInEnum();
    }
}

public enum BillingError
{
    /// <summary>This server has no billing provider set up.</summary>
    NotConfigured,

    /// <summary>The account's subscription doesn't allow this right now.</summary>
    Conflict,

    /// <summary>The provider failed or refused.</summary>
    ProviderFailed,
}

/// <summary>The message is shown to the user, so it never carries provider or server details.</summary>
public sealed class BillingException(BillingError error, string message) : Exception(message)
{
    public BillingError Error { get; } = error;
}
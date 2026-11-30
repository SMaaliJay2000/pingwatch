using FluentValidation;
using PingWatch.Application.Accounts;
using PingWatch.Domain;

namespace PingWatch.Application.Billing;

/// <summary>
/// What a signed-in user can do about their own subscription. None of it changes the plan:
/// only the provider's webhooks do that.
/// </summary>
public sealed class BillingService(
    IAccountReader accounts,
    IBillingProvider provider,
    IAccountReferences references)
{
    public async Task<BillingResponse> GetAsync(CancellationToken cancellationToken)
    {
        var account = await CurrentAsync(cancellationToken);
        var enabled = provider.IsConfigured;

        return new BillingResponse(
            enabled,
            account.Plan,
            account.SubscriptionStatus,
            // A paused subscription is on Free, where nothing is being billed.
            account.HasLiveSubscription && account.Plan != PlanTier.Free && account.BillingPriceId is { } price
                ? provider.PlanFor(price)?.Interval
                : null,
            account.HasLiveSubscription ? account.BillingEndsAt : null,
            CanSubscribe: enabled && !account.HasLiveSubscription,
            CanChangePlan: enabled && ChangeProblem(account) is null,
            CanManage: enabled && account.BillingCustomerId is not null);
    }

    public async Task<CheckoutResponse> CheckoutAsync(
        PlanChoice choice, CancellationToken cancellationToken)
    {
        await PlanChoiceValidator.Instance.ValidateAndThrowAsync(choice, cancellationToken);
        RequireConfigured();

        var account = await CurrentAsync(cancellationToken);
        if (account.HasLiveSubscription)
        {
            throw new BillingException(
                BillingError.Conflict,
                "You already have a subscription. Change its plan instead of buying another.");
        }

        return await provider.CreateCheckoutAsync(
            choice.Plan!.Value,
            choice.Interval!.Value,
            references.Create(account.Id),
            account.BillingCustomerId,
            cancellationToken);
    }

    public async Task<ChangePreviewResponse> PreviewChangeAsync(
        PlanChoice choice, CancellationToken cancellationToken)
    {
        var subscriptionId = await RequireChangeableAsync(choice, cancellationToken);

        return await provider.PreviewChangeAsync(
            subscriptionId, choice.Plan!.Value, choice.Interval!.Value, cancellationToken);
    }

    public async Task ChangePlanAsync(PlanChoice choice, CancellationToken cancellationToken)
    {
        var subscriptionId = await RequireChangeableAsync(choice, cancellationToken);

        await provider.ChangePlanAsync(
            subscriptionId, choice.Plan!.Value, choice.Interval!.Value, cancellationToken);
    }

    public async Task<PortalResponse> PortalAsync(CancellationToken cancellationToken)
    {
        RequireConfigured();
        var account = await CurrentAsync(cancellationToken);

        return account.BillingCustomerId is { } customerId
            ? new PortalResponse(await provider.CreatePortalUrlAsync(
                customerId,
                account.HasLiveSubscription ? account.BillingSubscriptionId : null,
                cancellationToken))
            : throw new BillingException(BillingError.Conflict, "There is no subscription to manage yet.");
    }

    private async Task<string> RequireChangeableAsync(PlanChoice choice, CancellationToken cancellationToken)
    {
        await PlanChoiceValidator.Instance.ValidateAndThrowAsync(choice, cancellationToken);
        RequireConfigured();

        var account = await CurrentAsync(cancellationToken);
        if (ChangeProblem(account) is { } problem)
        {
            throw new BillingException(BillingError.Conflict, problem);
        }

        var current = account.BillingPriceId is { } price ? provider.PlanFor(price) : null;
        if (current == (choice.Plan!.Value, choice.Interval!.Value))
        {
            throw new BillingException(BillingError.Conflict, "You are already on that plan.");
        }

        return account.BillingSubscriptionId!;
    }

    private static string? ChangeProblem(Account account)
    {
        if (!account.HasLiveSubscription)
        {
            return "There is no subscription to change.";
        }

        return account.SubscriptionStatus switch
        {
            SubscriptionStatus.PastDue =>
                "Your last payment failed. Update your payment details in Manage subscription first.",
            SubscriptionStatus.Paused =>
                "Your subscription is paused. Resume it in Manage subscription first.",
            _ when account.BillingEndsAt is not null =>
                "Your subscription is set to cancel. Keep it in Manage subscription first.",
            _ => null,
        };
    }

    private void RequireConfigured()
    {
        if (!provider.IsConfigured)
        {
            throw new BillingException(BillingError.NotConfigured, "Billing isn't set up on this server.");
        }
    }

    private async Task<Account> CurrentAsync(CancellationToken cancellationToken) =>
        await accounts.GetCurrentAsync(cancellationToken)
        ?? throw new InvalidOperationException("There is no current account.");
}
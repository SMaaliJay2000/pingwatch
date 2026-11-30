using PingWatch.Domain;

namespace PingWatch.Application.Billing;

/// <summary>A verified webhook. <paramref name="Subscription"/> is null for events we don't act on.</summary>
public sealed record BillingWebhook(
    string EventId, string EventType, DateTimeOffset OccurredAt, ProviderSubscription? Subscription);

/// <param name="Status">Active, PastDue, Paused or Cancelled.</param>
/// <param name="PriceIds">Every price on the subscription.</param>
/// <param name="AccountReference">What we attached at checkout, if the provider sent it back.</param>
public sealed record ProviderSubscription(
    string SubscriptionId,
    string CustomerId,
    SubscriptionStatus Status,
    IReadOnlyList<string> PriceIds,
    DateTimeOffset? EndsAt,
    string? AccountReference);

/// <summary>The merchant of record. Calls that reach it throw <see cref="BillingException"/>.</summary>
public interface IBillingProvider
{
    bool IsConfigured { get; }

    /// <summary>The plan one of our prices sells, or null for any other price.</summary>
    (PlanTier Plan, BillingInterval Interval)? PlanFor(string priceId);

    /// <summary>
    /// Starts a checkout for a new subscription. The reference comes back on the
    /// subscription's webhooks.
    /// </summary>
    Task<CheckoutResponse> CreateCheckoutAsync(
        PlanTier plan, BillingInterval interval, string accountReference, string? customerId,
        CancellationToken cancellationToken);

    Task<ChangePreviewResponse> PreviewChangeAsync(
        string subscriptionId, PlanTier plan, BillingInterval interval, CancellationToken cancellationToken);

    /// <summary>Charges or credits the difference now. Nothing changes if the payment fails.</summary>
    Task ChangePlanAsync(
        string subscriptionId, PlanTier plan, BillingInterval interval, CancellationToken cancellationToken);

    /// <summary>A short-lived signed-in link to the provider's customer portal.</summary>
    Task<string> CreatePortalUrlAsync(
        string customerId, string? subscriptionId, CancellationToken cancellationToken);

    /// <summary>Null when the signature isn't the provider's.</summary>
    BillingWebhook? ReadWebhook(string body, string? signature);
}

/// <summary>
/// Turns an account id into a value only we can make. Anyone can start a checkout with data
/// of their choosing, so a plain id would let them attach a subscription to someone else.
/// </summary>
public interface IAccountReferences
{
    string Create(Guid accountId);

    /// <summary>Null when the value isn't one we made.</summary>
    Guid? Read(string reference);
}

/// <summary>
/// Used by webhooks, which have no signed-in user and so no tenant. Every method
/// stays inside the account it is given.
/// </summary>
public interface IBillingStore
{
    Task<Guid?> FindAccountBySubscriptionAsync(string subscriptionId, CancellationToken cancellationToken);

    /// <summary>
    /// Runs the action in a transaction that holds the same account lock plan limit checks
    /// use. The account is tracked, and null if it doesn't exist.
    /// </summary>
    Task WithAccountLockAsync(
        Guid accountId, Func<Account?, Task> action, CancellationToken cancellationToken);

    Task<bool> IsProcessedAsync(string eventId, CancellationToken cancellationToken);

    void Record(BillingEvent billingEvent);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<UptimeMonitor>> MonitorsAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<Incident>> OpenIncidentsAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<AlertChannel>> ChannelsAsync(Guid accountId, CancellationToken cancellationToken);

    Task<IReadOnlyList<MonitorChannel>> MonitorChannelsAsync(
        Guid accountId, CancellationToken cancellationToken);

    /// <summary>The account owner's verified address.</summary>
    Task<string?> FindOwnerEmailAsync(Guid accountId, CancellationToken cancellationToken);

    void Add(AlertChannel channel);

    void Add(MonitorChannel link);

    Task SaveAsync(CancellationToken cancellationToken);
}
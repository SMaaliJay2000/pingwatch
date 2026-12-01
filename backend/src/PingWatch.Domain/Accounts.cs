namespace PingWatch.Domain;

/// <summary>A row that belongs to one account. The DbContext filters these by tenant.</summary>
public interface ITenantOwned
{
    Guid AccountId { get; }
}

public class Account
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public PlanTier Plan { get; set; } = PlanTier.Free;
    public string? BillingCustomerId { get; set; }
    public SubscriptionStatus SubscriptionStatus { get; set; } = SubscriptionStatus.None;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string? BillingSubscriptionId { get; set; }
    public string? BillingPriceId { get; set; }

    /// <summary>When the newest billing event that was applied happened.</summary>
    public DateTimeOffset? BillingUpdatedAt { get; set; }

    /// <summary>Set when the subscription is due to be cancelled.</summary>
    public DateTimeOffset? BillingEndsAt { get; set; }

    /// <summary>An IANA id, such as Asia/Colombo. Null until the owner chooses one.</summary>
    public string? TimeZone { get; set; }

    /// <summary>
    /// A subscription that still exists at the provider, even if paused or unpaid.
    /// Starting another one would charge the customer twice.
    /// </summary>
    public bool HasLiveSubscription =>
        BillingSubscriptionId is not null
        && SubscriptionStatus is SubscriptionStatus.Active or SubscriptionStatus.PastDue
            or SubscriptionStatus.Paused;

    /// <summary>A subscription that will charge again unless someone cancels it.</summary>
    public bool HasRenewingSubscription => HasLiveSubscription && BillingEndsAt is null;
    
    /// <summary>
    /// Takes on a subscription's state. Events can arrive in any order, so an older one must
    /// not undo a newer one, and a second subscription must not replace a live one.
    /// </summary>
    public SubscriptionOutcome ApplySubscription(SubscriptionUpdate update)
    {
        if (HasLiveSubscription && BillingSubscriptionId != update.SubscriptionId)
        {
            return SubscriptionOutcome.OtherSubscription;
        }

        if (update.OccurredAt < BillingUpdatedAt)
        {
            return SubscriptionOutcome.Stale;
        }

        Plan = update.Plan;
        SubscriptionStatus = update.Status;
        BillingSubscriptionId = update.SubscriptionId;
        BillingCustomerId = update.CustomerId;
        BillingPriceId = update.PriceId;
        BillingUpdatedAt = update.OccurredAt;
        BillingEndsAt = update.EndsAt;

        return SubscriptionOutcome.Applied;
    }
}
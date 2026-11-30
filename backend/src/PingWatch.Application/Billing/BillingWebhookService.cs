using Microsoft.Extensions.Logging;
using PingWatch.Application.Alerts;
using PingWatch.Domain;

namespace PingWatch.Application.Billing;

/// <summary>
/// Applies the provider's subscription events. Anything thrown here answers the webhook with
/// an error, so the provider sends it again and nothing is lost.
/// </summary>
public sealed class BillingWebhookService(
    IBillingStore store,
    IBillingProvider provider,
    IAccountReferences references,
    IChannelProtector protector,
    TimeProvider time,
    ILogger<BillingWebhookService> logger)
{
    public async Task HandleAsync(BillingWebhook webhook, CancellationToken cancellationToken)
    {
        if (webhook.Subscription is not { } subscription)
        {
            return;
        }

        // A subscription we know is trusted over whatever data came with it.
        var accountId =
            await store.FindAccountBySubscriptionAsync(subscription.SubscriptionId, cancellationToken)
            ?? (subscription.AccountReference is { } reference ? references.Read(reference) : null);

        if (accountId is null)
        {
            // Sending it again wouldn't help, so it is accepted. Someone has to look at this.
            logger.LogError(
                "No account for subscription {SubscriptionId} in billing event {EventId}",
                subscription.SubscriptionId, webhook.EventId);
            return;
        }

        await store.WithAccountLockAsync(
            accountId.Value,
            account => ApplyAsync(account, webhook, subscription, cancellationToken),
            cancellationToken);
    }

    private async Task ApplyAsync(
        Account? account, BillingWebhook webhook, ProviderSubscription subscription,
        CancellationToken cancellationToken)
    {
        if (account is null)
        {
            logger.LogError("Billing event {EventId} is for an account that doesn't exist", webhook.EventId);
            return;
        }

        // Under the lock, so two deliveries at once can't both get past this.
        if (await store.IsProcessedAsync(webhook.EventId, cancellationToken))
        {
            return;
        }

        var previous = account.Plan;
        var (plan, priceId) = Priced(subscription);
        var outcome = account.ApplySubscription(new SubscriptionUpdate(
            subscription.SubscriptionId, subscription.CustomerId, subscription.Status, plan, priceId,
            webhook.OccurredAt, subscription.EndsAt));

        if (outcome == SubscriptionOutcome.OtherSubscription
            && subscription.Status != SubscriptionStatus.Cancelled)
        {
            // Either the old one's cancellation is still on its way, and a retry will then work,
            // or the customer really is paying twice. Failing keeps it visible at the provider.
            logger.LogError(
                "Account {AccountId} has subscription {Current}, but {Other} is live too",
                account.Id, account.BillingSubscriptionId, subscription.SubscriptionId);
            throw new BillingException(BillingError.Conflict, "The account has another live subscription.");
        }

        store.Record(new BillingEvent
        {
            Id = webhook.EventId,
            Type = webhook.EventType,
            OccurredAt = webhook.OccurredAt,
            ReceivedAt = time.GetUtcNow(),
        });

        if (outcome == SubscriptionOutcome.Applied && account.Plan < previous)
        {
            await DowngradeAsync(account, Plans.For(previous), cancellationToken);
        }

        await store.SaveAsync(cancellationToken);
    }

    private (PlanTier Plan, string? PriceId) Priced(ProviderSubscription subscription)
    {
        var priceId = subscription.PriceIds.FirstOrDefault(id => provider.PlanFor(id) is not null);

        if (subscription.Status is SubscriptionStatus.Paused or SubscriptionStatus.Cancelled)
        {
            return (PlanTier.Free, priceId);
        }

        // Most likely a price id is missing from our settings. Once fixed, a retry succeeds.
        return priceId is null
            ? throw new InvalidOperationException(
                $"Subscription {subscription.SubscriptionId} has none of the configured prices.")
            : (provider.PlanFor(priceId)!.Value.Plan, priceId);
    }

    // SPEC section 3: monitors over the new limit are paused, never deleted. Shorter intervals
    // need nothing here, because the scheduler already holds each plan to its minimum.
    private async Task DowngradeAsync(
        Account account, PlanLimits before, CancellationToken cancellationToken)
    {
        var limits = Plans.For(account.Plan);
        var monitors = await store.MonitorsAsync(account.Id, cancellationToken);
        var paused = Downgrade.MonitorsToPause(monitors, limits);
        var openIncidents = (await store.OpenIncidentsAsync(account.Id, cancellationToken))
            .ToDictionary(i => i.MonitorId);
        var now = time.GetUtcNow();

        foreach (var monitor in paused)
        {
            monitor.Pause();
            // As when a user pauses: downtime can't be measured from here on.
            if (openIncidents.TryGetValue(monitor.Id, out var incident))
            {
                incident.Resolve(now);
            }
        }

        var rescued = await KeepAlertingAsync(account, monitors, before, limits, cancellationToken);

        logger.LogInformation(
            "Account {AccountId} moved to {Plan}: {Paused} monitors paused, {Rescued} given an email alert",
            account.Id, account.Plan, paused.Count, rescued);
    }

    // A monitor whose only alerts were on channels the new plan lacks would go quiet without
    // anyone noticing, so it gets the owner's email. One that had no alerts before is left alone.
    private async Task<int> KeepAlertingAsync(
        Account account, IReadOnlyList<UptimeMonitor> monitors, PlanLimits before, PlanLimits after,
        CancellationToken cancellationToken)
    {
        var channels = (await store.ChannelsAsync(account.Id, cancellationToken)).ToDictionary(c => c.Id);
        var links = (await store.MonitorChannelsAsync(account.Id, cancellationToken))
            .ToLookup(l => l.MonitorId, l => channels[l.ChannelId]);

        var silenced = monitors
            .Where(m => links[m.Id].Any(c => Delivers(c, before))
                && !links[m.Id].Any(c => Delivers(c, after)))
            .ToList();

        if (silenced.Count == 0
            || await store.FindOwnerEmailAsync(account.Id, cancellationToken) is not { } ownerEmail)
        {
            return 0;
        }

        var email = channels.Values.FirstOrDefault(c => c.Type == AlertChannelType.Email
            && string.Equals(
                protector.Unprotect(c.ConfigJson).Email, ownerEmail, StringComparison.OrdinalIgnoreCase));

        if (email is null)
        {
            email = new AlertChannel
            {
                AccountId = account.Id,
                Type = AlertChannelType.Email,
                ConfigJson = protector.Protect(new ChannelConfig(Email: ownerEmail)),
            };
            store.Add(email);
        }

        // The owner has proved the address is theirs.
        email.IsVerified = true;

        foreach (var monitor in silenced.Where(m => !links[m.Id].Any(c => c.Id == email.Id)))
        {
            store.Add(new MonitorChannel { AccountId = account.Id, MonitorId = monitor.Id, ChannelId = email.Id });
        }

        return silenced.Count;
    }

    // The dispatcher's own rule: the plan allows the type, and an email address has agreed.
    private static bool Delivers(AlertChannel channel, PlanLimits limits) =>
        limits.AllowsChannel(channel.Type) && (channel.Type != AlertChannelType.Email || channel.IsVerified);
}
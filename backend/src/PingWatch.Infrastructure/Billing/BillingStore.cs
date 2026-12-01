using Microsoft.EntityFrameworkCore;
using PingWatch.Application.Billing;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Billing;

// Webhooks have no signed-in user, so the global query filters would match nothing. They are
// switched off here, and every query for an account's data MUST filter on that account itself.
internal sealed class BillingStore(PingWatchDbContext db) : IBillingStore
{
    public Task<Guid?> FindAccountBySubscriptionAsync(
        string subscriptionId, CancellationToken cancellationToken) =>
        db.Accounts.IgnoreQueryFilters()
            .Where(a => a.BillingSubscriptionId == subscriptionId)
            .Select(a => (Guid?)a.Id)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task WithAccountLockAsync(
        Guid accountId, Func<Account?, Task> action, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The same lock creating or resuming a monitor takes, so neither can slip past a downgrade.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM accounts WHERE id = {accountId} FOR NO KEY UPDATE", cancellationToken);

        var account = await db.Accounts.IgnoreQueryFilters()
            .SingleOrDefaultAsync(a => a.Id == accountId, cancellationToken);

        await action(account);
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<bool> IsProcessedAsync(string eventId, CancellationToken cancellationToken) =>
        db.BillingEvents.AnyAsync(e => e.Id == eventId, cancellationToken);

    public void Record(BillingEvent billingEvent) => db.BillingEvents.Add(billingEvent);

    public async Task<IReadOnlyList<UptimeMonitor>> MonitorsAsync(
        Guid accountId, CancellationToken cancellationToken) =>
        await db.Monitors.IgnoreQueryFilters()
            .Where(m => m.AccountId == accountId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Incident>> OpenIncidentsAsync(
        Guid accountId, CancellationToken cancellationToken) =>
        await db.Incidents.IgnoreQueryFilters()
            .Where(i => i.AccountId == accountId && i.ResolvedAt == null)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AlertChannel>> ChannelsAsync(
        Guid accountId, CancellationToken cancellationToken) =>
        await db.AlertChannels.IgnoreQueryFilters()
            .Where(c => c.AccountId == accountId)
            .OrderBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<MonitorChannel>> MonitorChannelsAsync(
        Guid accountId, CancellationToken cancellationToken) =>
        await db.MonitorChannels.IgnoreQueryFilters().AsNoTracking()
            .Where(l => l.AccountId == accountId)
            .ToListAsync(cancellationToken);

    public Task<string?> FindOwnerEmailAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Users
            .Where(u => u.AccountId == accountId && u.EmailConfirmed && u.Role == UserRole.Owner)
            .OrderBy(u => u.CreatedAt)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(AlertChannel channel) => db.AlertChannels.Add(channel);

    public void Add(MonitorChannel link) => db.MonitorChannels.Add(link);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}

using Microsoft.EntityFrameworkCore;
using PingWatch.Application;
using PingWatch.Application.Alerts;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Alerts;

// Scoped to the tenant by the global query filters. Users aren't filtered, so those queries say so.
internal sealed class ChannelStore(PingWatchDbContext db, ITenantContext tenant) : IChannelStore
{
    public async Task<IReadOnlyList<AlertChannel>> ListAsync(CancellationToken cancellationToken) =>
        // Version 7 ids sort by creation time.
        await db.AlertChannels.AsNoTracking().OrderBy(c => c.Id).ToListAsync(cancellationToken);

    public Task<AlertChannel?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.AlertChannels.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<AlertChannel?> FindForVerificationAsync(Guid id, CancellationToken cancellationToken) =>
        db.AlertChannels.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> IsAccountEmailAsync(string email, CancellationToken cancellationToken)
    {
        // How Identity's default normalizer stores it.
        var normalized = email.ToUpperInvariant();

        return db.Users.AnyAsync(
            u => u.AccountId == tenant.AccountId && u.EmailConfirmed && u.NormalizedEmail == normalized,
            cancellationToken);
    }

    public Task<string?> FindOwnerEmailAsync(CancellationToken cancellationToken) =>
        db.Users
            .Where(u => u.AccountId == tenant.AccountId && u.EmailConfirmed && u.Role == UserRole.Owner)
            .OrderBy(u => u.CreatedAt)
            .Select(u => u.Email)
            .FirstOrDefaultAsync(cancellationToken);

    public void Add(AlertChannel channel) => db.AlertChannels.Add(channel);

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        await db.AlertChannels.Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
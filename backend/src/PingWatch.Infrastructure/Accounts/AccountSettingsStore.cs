using Microsoft.EntityFrameworkCore;
using PingWatch.Application.Accounts;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Accounts;

// No account_id conditions here: the global query filter scopes both to the current tenant.
internal sealed class AccountSettingsStore(PingWatchDbContext db) : IAccountSettingsStore
{
    public Task UpdateProfileAsync(string name, string? timeZone, CancellationToken cancellationToken) =>
        db.Accounts.ExecuteUpdateAsync(
            s => s.SetProperty(a => a.Name, name).SetProperty(a => a.TimeZone, timeZone),
            cancellationToken);

    // The foreign keys cascade to users, sign-ins, monitors and all they own.
    public Task DeleteAsync(CancellationToken cancellationToken) =>
        db.Accounts.ExecuteDeleteAsync(cancellationToken);
}
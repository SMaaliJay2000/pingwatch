using Microsoft.EntityFrameworkCore;
using Npgsql;
using PingWatch.Application.StatusPages;
using PingWatch.Domain;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.StatusPages;

// Every query is scoped to the tenant by the global query filters.
internal sealed class StatusPageStore(PingWatchDbContext db) : IStatusPageStore
{
    private const string SlugIndex = "ix_status_pages_slug";
    private const string CustomDomainIndex = "ix_status_pages_custom_domain";

    public async Task<IReadOnlyList<StatusPage>> ListAsync(CancellationToken cancellationToken) =>
        // Version 7 ids sort by creation time.
        await db.StatusPages.AsNoTracking().OrderBy(p => p.Id).ToListAsync(cancellationToken);

    public Task<StatusPage?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        db.StatusPages.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task<ILookup<Guid, StatusPageMonitorItem>> MonitorsAsync(
        IReadOnlyCollection<Guid> pageIds, CancellationToken cancellationToken)
    {
        var rows = await db.StatusPageMonitors.AsNoTracking()
            .Where(m => pageIds.Contains(m.StatusPageId))
            .OrderBy(m => m.SortOrder).ThenBy(m => m.MonitorId)
            .ToListAsync(cancellationToken);

        return rows.ToLookup(
            m => m.StatusPageId, m => new StatusPageMonitorItem(m.MonitorId, m.DisplayName));
    }

    public void Add(StatusPage page) => db.StatusPages.Add(page);

    public async Task SetMonitorsAsync(
        StatusPage page, IReadOnlyList<StatusPageMonitorItem> items, CancellationToken cancellationToken)
    {
        var current = await db.StatusPageMonitors
            .Where(m => m.StatusPageId == page.Id)
            .ToDictionaryAsync(m => m.MonitorId, cancellationToken);

        for (var position = 0; position < items.Count; position++)
        {
            var item = items[position];

            if (!current.Remove(item.MonitorId, out var row))
            {
                row = new StatusPageMonitor
                {
                    AccountId = page.AccountId,
                    StatusPageId = page.Id,
                    MonitorId = item.MonitorId,
                };
                db.StatusPageMonitors.Add(row);
            }

            row.DisplayName = item.DisplayName;
            row.SortOrder = position;
        }

        // What is left is no longer on the page.
        db.StatusPageMonitors.RemoveRange(current.Values);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        await db.StatusPages.Where(p => p.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;

    public async Task<string?> TrySaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: SlugIndex,
        })
        {
            return nameof(StatusPage.Slug);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: CustomDomainIndex,
        })
        {
            return nameof(StatusPage.CustomDomain);
        }
    }
}
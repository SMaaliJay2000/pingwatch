using FluentValidation;
using FluentValidation.Results;
using PingWatch.Application.Accounts;
using PingWatch.Application.Monitors;
using PingWatch.Domain;

namespace PingWatch.Application.StatusPages;

/// <summary>Status pages of the current tenant only.</summary>
public interface IStatusPageStore
{
    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<StatusPage>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Tracked: changes are stored by <see cref="TrySaveAsync"/>.</summary>
    Task<StatusPage?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The monitors each page shows, in order.</summary>
    Task<ILookup<Guid, StatusPageMonitorItem>> MonitorsAsync(
        IReadOnlyCollection<Guid> pageIds, CancellationToken cancellationToken);

    void Add(StatusPage page);

    /// <summary>Replaces the page's monitors. Stored by <see cref="TrySaveAsync"/>.</summary>
    Task SetMonitorsAsync(
        StatusPage page, IReadOnlyList<StatusPageMonitorItem> items, CancellationToken cancellationToken);

    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// False, with nothing saved, when another page has the slug. The database decides,
    /// so no query ever has to look into other accounts.
    /// </summary>
    Task<bool> TrySaveAsync(CancellationToken cancellationToken);
}

public sealed class StatusPageService(
    IStatusPageStore pages,
    IMonitorStore monitors,
    IAccountReader accounts,
    ITenantContext tenant)
{
    public async Task<IReadOnlyList<StatusPageResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var all = await pages.ListAsync(cancellationToken);
        var items = await pages.MonitorsAsync([.. all.Select(p => p.Id)], cancellationToken);

        return [.. all.Select(p => ToResponse(p, [.. items[p.Id]]))];
    }

    public async Task<StatusPageResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var page = await pages.FindAsync(id, cancellationToken);
        return page is null ? null : await ToResponseAsync(page, cancellationToken);
    }

    public async Task<StatusPageResponse> CreateAsync(
        StatusPageRequest request, CancellationToken cancellationToken)
    {
        request = Normalize(request);
        await StatusPageValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        var accountId = tenant.AccountId ?? throw new InvalidOperationException("There is no current account.");
        var account = await accounts.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("There is no current account.");
        var limits = Plans.For(account.Plan);

        return await monitors.WithAccountLockAsync(
            async () =>
            {
                // Hidden pages count too.
                if (!limits.CanAddStatusPage(await accounts.CountStatusPagesAsync(cancellationToken)))
                {
                    var noun = limits.MaxStatusPages == 1 ? "status page" : "status pages";
                    throw new PlanLimitException($"Your plan allows {limits.MaxStatusPages} {noun}.");
                }

                IReadOnlyList<StatusPageMonitorItem> items = request.Monitors ?? [];
                await RequireOwnMonitorsAsync(items, cancellationToken);

                var page = new StatusPage { AccountId = accountId, Slug = "", Title = "" };
                Apply(page, request);
                page.IsPublic = request.IsPublic ?? true;
                pages.Add(page);
                await pages.SetMonitorsAsync(page, items, cancellationToken);
                await SaveAsync(cancellationToken);

                return ToResponse(page, items);
            },
            cancellationToken);
    }

    public async Task<StatusPageResponse?> UpdateAsync(
        Guid id, StatusPageRequest request, CancellationToken cancellationToken)
    {
        request = Normalize(request);
        await StatusPageValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        var page = await pages.FindAsync(id, cancellationToken);
        if (page is null)
        {
            return null;
        }

        if (request.Monitors is not null)
        {
            await RequireOwnMonitorsAsync(request.Monitors, cancellationToken);
            await pages.SetMonitorsAsync(page, request.Monitors, cancellationToken);
        }

        Apply(page, request);
        page.IsPublic = request.IsPublic ?? page.IsPublic;
        await SaveAsync(cancellationToken);

        return await ToResponseAsync(page, cancellationToken);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        pages.DeleteAsync(id, cancellationToken);

    private async Task RequireOwnMonitorsAsync(
        IReadOnlyList<StatusPageMonitorItem> items, CancellationToken cancellationToken)
    {
        var own = (await monitors.ListAsync(cancellationToken)).Select(m => m.Id).ToHashSet();

        if (!items.All(i => own.Contains(i.MonitorId)))
        {
            throw Invalid("Monitors", "One of these monitors doesn't exist.");
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (!await pages.TrySaveAsync(cancellationToken))
        {
            throw Invalid("Slug", "That address is already taken. Choose another.");
        }
    }

    private async Task<StatusPageResponse> ToResponseAsync(StatusPage page, CancellationToken cancellationToken)
    {
        var items = await pages.MonitorsAsync([page.Id], cancellationToken);
        return ToResponse(page, [.. items[page.Id]]);
    }

    private static StatusPageResponse ToResponse(StatusPage page, IReadOnlyList<StatusPageMonitorItem> items) =>
        new(page.Id, page.Slug, page.Title, page.LogoUrl, page.IsPublic, items);

    // The request is already normalized and validated.
    private static void Apply(StatusPage page, StatusPageRequest request)
    {
        page.Slug = request.Slug!;
        page.Title = request.Title!;
        page.LogoUrl = request.LogoUrl;
    }

    private static StatusPageRequest Normalize(StatusPageRequest request) => request with
    {
        Slug = request.Slug?.Trim().ToLowerInvariant(),
        Title = request.Title?.Trim(),
        LogoUrl = Blank(request.LogoUrl),
        Monitors = request.Monitors is null
            ? null
            : [.. request.Monitors.Select(i => i is null ? i! : i with { DisplayName = Blank(i.DisplayName) })],
    };

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ValidationException Invalid(string property, string message) =>
        new([new ValidationFailure(property, message)]);
}
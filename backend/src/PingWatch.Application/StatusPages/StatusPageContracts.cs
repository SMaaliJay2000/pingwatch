using System.Text.RegularExpressions;
using FluentValidation;
using PingWatch.Domain;

namespace PingWatch.Application.StatusPages;

/// <summary>
/// Body of create and update. <paramref name="Monitors"/> is in the order the page shows them.
/// Leaving it, <paramref name="IsPublic"/> or <paramref name="CustomDomain"/> out on update keeps
/// what is there. On create they mean no monitors, published, and no domain.
/// An empty <paramref name="CustomDomain"/> removes the domain.
/// </summary>
public sealed record StatusPageRequest(
    string? Slug,
    string? Title,
    string? LogoUrl = null,
    bool? IsPublic = null,
    IReadOnlyList<StatusPageMonitorItem>? Monitors = null,
    string? CustomDomain = null);

/// <summary>Without a display name, the page shows the monitor's own name.</summary>
public sealed record StatusPageMonitorItem(Guid MonitorId, string? DisplayName = null);

public sealed record StatusPageResponse(
    Guid Id,
    string Slug,
    string Title,
    string? LogoUrl,
    bool IsPublic,
    IReadOnlyList<StatusPageMonitorItem> Monitors,
    string? CustomDomain = null);

/// <summary>
/// Everything an anonymous visitor may see. No ids, URLs, hosts or failure causes:
/// a cause can quote the text a keyword check looks for.
/// </summary>
public sealed record PublicStatusResponse(
    string Title,
    string? LogoUrl,
    OverallStatus Overall,
    DateTimeOffset UpdatedAt,
    DateOnly FirstDay,
    IReadOnlyList<PublicMonitor> Monitors,
    IReadOnlyList<PublicIncident> Incidents);

/// <summary>
/// <paramref name="Days"/> has one uptime percentage per UTC day, from
/// <see cref="PublicStatusResponse.FirstDay"/> to today. Null means no checks that day.
/// </summary>
public sealed record PublicMonitor(
    string Name, MonitorStatus Status, decimal? Uptime90d, IReadOnlyList<decimal?> Days);

public sealed record PublicIncident(
    string MonitorName, DateTimeOffset StartedAt, DateTimeOffset? ResolvedAt, int? DurationSec);

public sealed partial class StatusPageValidator : AbstractValidator<StatusPageRequest>
{
    public const int MaxMonitors = 100;
    private const int MaxDisplayName = 200;

    public static StatusPageValidator Instance { get; } = new();

    private StatusPageValidator()
    {
        RuleFor(x => x.Slug)
            .Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Length(3, 63)
            .Matches(SlugPattern())
            .WithMessage("Use lowercase letters and numbers, with single hyphens between them.");

        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);

        // Only the visitor's browser loads it. https, so the page has no insecure content.
        RuleFor(x => x.LogoUrl)
            .Cascade(CascadeMode.Stop)
            .MaximumLength(2048)
            .Must(BeHttpsUrl).WithMessage("Enter a full https URL, without a username or password.")
            .When(x => !string.IsNullOrEmpty(x.LogoUrl));

        RuleFor(x => x.CustomDomain)
            .Must(domain => CustomDomains.IsValid(domain!))
            .WithMessage("Enter a name such as status.example.com, without https:// or a path.")
            .When(x => !string.IsNullOrEmpty(x.CustomDomain));

        RuleFor(x => x.Monitors)
            .Cascade(CascadeMode.Stop)
            .Must(items => items!.Count <= MaxMonitors)
            .WithMessage($"A page can show {MaxMonitors} monitors at the most.")
            .Must(items => items!.All(i => i is not null))
            .WithMessage("A monitor entry is empty.")
            .Must(items => items!.Select(i => i.MonitorId).Distinct().Count() == items!.Count)
            .WithMessage("A monitor is listed twice.")
            .Must(items => items!.All(i => (i.DisplayName?.Length ?? 0) <= MaxDisplayName))
            .WithMessage($"A display name can have {MaxDisplayName} characters at the most.")
            .When(x => x.Monitors is not null);
    }

    private static bool BeHttpsUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Length > 0
        && uri.UserInfo.Length == 0;

    [GeneratedRegex(@"^[a-z0-9]+(-[a-z0-9]+)*\z")]
    private static partial Regex SlugPattern();
}
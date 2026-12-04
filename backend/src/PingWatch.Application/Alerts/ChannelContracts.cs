using System.Net.Mail;
using FluentValidation;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>
/// Body of create and update. On update, a field left out keeps its value, because
/// URLs and secrets are never sent back in full. An empty secret removes it.
/// </summary>
public sealed record ChannelRequest(
    AlertChannelType? Type = null,
    string? Email = null,
    string? Url = null,
    string? Secret = null,
    bool? SendReminders = null);

/// <summary><paramref name="Url"/> is masked: anyone holding a chat webhook URL can post to it.</summary>
public sealed record ChannelResponse(
    Guid Id,
    AlertChannelType Type,
    string? Email,
    string? Url,
    bool HasSecret,
    bool IsVerified,
    bool SendReminders,
    // Telegram: the chat that was linked, and while a link is open, where to press Start.
    string? ChatName = null,
    string? TelegramLink = null,
    string? TelegramGroupLink = null);

public sealed record ChannelTestResponse(bool Success, string? Error);

public sealed record VerifyChannelRequest(string? Token);

/// <summary>Checks a channel as it will be stored, after an update is merged with what is there.</summary>
public sealed class ChannelValidator : AbstractValidator<ChannelRequest>
{
    public static ChannelValidator Instance { get; } = new();

    private ChannelValidator()
    {
        RuleFor(x => x.Type)
            .Cascade(CascadeMode.Stop)
            .NotNull()
            .IsInEnum()
            .Must(type => type is not AlertChannelType.Sms)
            .WithMessage("This channel type is not available yet.");

        When(x => x.Type is AlertChannelType.Email, () =>
        {
            RuleFor(x => x.Email)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(254)
                // Exactly one bare address: a list would send to every address in it.
                .Must(BeOneAddress).WithMessage("Enter one email address.");
        });

        When(x => x.Type is AlertChannelType.Webhook, () =>
        {
            RuleFor(x => x.Url)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(2048)
                .Must(url => Parse(url) is not null)
                .WithMessage("Enter a full http or https URL, without a username or password.");
            RuleFor(x => x.Secret).MaximumLength(256);
        });

        When(x => x.Type is AlertChannelType.Slack, () =>
        {
            RuleFor(x => x.Url)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(2048)
                .Must(url => Parse(url) is { Scheme: "https", Host: "hooks.slack.com" })
                .WithMessage("Paste a Slack incoming webhook URL (https://hooks.slack.com/...).");
        });

        When(x => x.Type is AlertChannelType.Discord, () =>
        {
            RuleFor(x => x.Url)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(2048)
                .Must(url => Parse(url) is { Scheme: "https", Host: "discord.com" or "discordapp.com" } uri
                    && uri.AbsolutePath.StartsWith("/api/webhooks/", StringComparison.Ordinal))
                .WithMessage("Paste a Discord webhook URL (https://discord.com/api/webhooks/...).");
        });

        When(x => x.Type is AlertChannelType.Teams, () =>
        {
            RuleFor(x => x.Url)
                .Cascade(CascadeMode.Stop)
                .NotEmpty()
                .MaximumLength(2048)
                .Must(BeTeamsWorkflowUrl)
                .WithMessage("Paste the webhook URL of a Teams workflow. Old connector links no longer work.");
        });
    }

    // Teams webhooks are Power Automate workflows. The older ones, on webhook.office.com,
    // were switched off in May 2026.
    private static bool BeTeamsWorkflowUrl(string? value) =>
        Parse(value) is { Scheme: "https" } uri
        && (uri.Host.EndsWith(".api.powerplatform.com", StringComparison.Ordinal)
            || uri.Host.EndsWith(".logic.azure.com", StringComparison.Ordinal));

    private static bool BeOneAddress(string? value) =>
        MailAddress.TryCreate(value, out var address) && address.Address == value;

    // Where the URL leads is checked by the SSRF guard when it is used,
    // because a name can start resolving to an internal address later.
    private static Uri? Parse(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Length > 0
        && uri.UserInfo.Length == 0
            ? uri
            : null;
}
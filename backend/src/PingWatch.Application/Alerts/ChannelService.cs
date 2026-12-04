using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using PingWatch.Application.Accounts;
using PingWatch.Application.Auth;
using PingWatch.Application.Email;
using PingWatch.Application.Monitors;
using PingWatch.Domain;

namespace PingWatch.Application.Alerts;

/// <summary>Channels of the current tenant, except where a method says otherwise.</summary>
public interface IChannelStore
{
    /// <summary>Oldest first.</summary>
    Task<IReadOnlyList<AlertChannel>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Tracked: changes are stored by <see cref="SaveAsync"/>.</summary>
    Task<AlertChannel?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Looks in every account. Only for confirmation links, which are anonymous
    /// and carry a channel id that we signed.
    /// </summary>
    Task<AlertChannel?> FindForVerificationAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Whether a user of this account has proved they own the address.</summary>
    Task<bool> IsAccountEmailAsync(string email, CancellationToken cancellationToken);

    /// <summary>The account owner's verified address.</summary>
    Task<string?> FindOwnerEmailAsync(CancellationToken cancellationToken);

    void Add(AlertChannel channel);

    /// <summary>Deletes the channel and, through the database, its links, queued alerts and log.</summary>
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken);

    Task SaveAsync(CancellationToken cancellationToken);
}

public sealed class ChannelService(
    IChannelStore channels,
    IMonitorStore accountLock,
    IAccountReader accounts,
    ITenantContext tenant,
    IChannelProtector protector,
    IEnumerable<IAlertSender> senders,
    IEmailSender email,
    IConfirmationThrottle confirmations,
    TelegramOptions telegram,
    AuthLinkOptions links,
    TimeProvider time,
    ILogger<ChannelService> logger)
{
    /// <summary>Not a plan limit. It stops one account being used to send mail to many strangers.</summary>
    public const int MaxChannels = 20;
    
    public const string UnprovenAddressMessage =
        "Before it's added, only your own address can be tested. Add the channel, "
        + "and we'll email this address to ask it to agree.";

    public async Task<IReadOnlyList<ChannelResponse>> ListAsync(CancellationToken cancellationToken) =>
        [.. (await channels.ListAsync(cancellationToken)).Select(ToResponse)];

    public async Task<ChannelResponse?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var channel = await channels.FindAsync(id, cancellationToken);
        return channel is null ? null : ToResponse(channel);
    }

    public async Task<ChannelResponse> CreateAsync(ChannelRequest request, CancellationToken cancellationToken)
    {
        request = Normalize(request);
        await ChannelValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        var type = request.Type!.Value;
        await RequirePlanAllowsAsync(type, cancellationToken);

        var config = ConfigFor(type, request);
        if (type == AlertChannelType.Telegram)
        {
            RequireTelegram();
            config = NewTelegramLink(config);
        }

        var channel = await accountLock.WithAccountLockAsync(
            async () =>
            {
                if ((await channels.ListAsync(cancellationToken)).Count >= MaxChannels)
                {
                    throw Invalid("Type", $"An account can have at most {MaxChannels} alert channels.");
                }

                var created = new AlertChannel
                {
                    AccountId = AccountId,
                    Type = type,
                    ConfigJson = protector.Protect(config),
                    SendReminders = request.SendReminders ?? true,
                    IsVerified = type == AlertChannelType.Email
                        && await channels.IsAccountEmailAsync(config.Email!, cancellationToken),
                };
                channels.Add(created);
                await channels.SaveAsync(cancellationToken);
                return created;
            },
            cancellationToken);

        // After the commit, so the link can't arrive before the channel exists.
        await SendConfirmationIfNeededAsync(channel, config, cancellationToken);
        return ToResponse(channel);
    }

    public async Task<ChannelResponse?> UpdateAsync(
        Guid id, ChannelRequest request, CancellationToken cancellationToken)
    {
        var channel = await channels.FindAsync(id, cancellationToken);
        if (channel is null)
        {
            return null;
        }

        if (request.Type is { } requested && requested != channel.Type)
        {
            throw Invalid("Type", "A channel's type can't change. Delete it and add a new one.");
        }

        var current = protector.Unprotect(channel.ConfigJson);
        var merged = Normalize(new ChannelRequest(
            channel.Type,
            request.Email ?? current.Email,
            request.Url ?? current.Url,
            request.Secret ?? current.Secret,
            request.SendReminders ?? channel.SendReminders));
        await ChannelValidator.Instance.ValidateAndThrowAsync(merged, cancellationToken);
        await RequirePlanAllowsAsync(channel.Type, cancellationToken);

        // A Telegram channel has nothing to edit but its reminders. Its chat is kept.
        var config = channel.Type == AlertChannelType.Telegram ? current : ConfigFor(channel.Type, merged);
        var destinationChanged = config.Url != current.Url
            || !string.Equals(config.Email, current.Email, StringComparison.OrdinalIgnoreCase);

        channel.ConfigJson = protector.Protect(config);
        channel.SendReminders = merged.SendReminders!.Value;

        if (destinationChanged)
        {
            channel.IsVerified = channel.Type == AlertChannelType.Email
                && await channels.IsAccountEmailAsync(config.Email!, cancellationToken);
        }

        await channels.SaveAsync(cancellationToken);

        if (destinationChanged)
        {
            await SendConfirmationIfNeededAsync(channel, config, cancellationToken);
        }

        return ToResponse(channel);
    }

    public Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken) =>
        channels.DeleteAsync(id, cancellationToken);

    /// <summary>Sends a sample alert now. Test alerts are not written to alert_log.</summary>
    public async Task<ChannelTestResponse?> TestAsync(Guid id, CancellationToken cancellationToken)
    {
        var channel = await channels.FindAsync(id, cancellationToken);
        if (channel is null)
        {
            return null;
        }

        var account = await RequirePlanAllowsAsync(channel.Type, cancellationToken);
        var config = protector.Unprotect(channel.ConfigJson);

        if (channel.Type == AlertChannelType.Telegram && config.ChatId is null)
        {
            return new ChannelTestResponse(
                false, "This channel isn't connected to a Telegram chat yet. Press Connect and then Start in Telegram.");
        }

        // An address that hasn't agreed gets nothing but the request to agree.
        if (channel.Type == AlertChannelType.Email && !channel.IsVerified)
        {
            var sent = await SendConfirmationIfNeededAsync(channel, config, cancellationToken);
            return new ChannelTestResponse(
                false,
                sent
                    ? "The address isn't confirmed yet. We sent the confirmation email again."
                    : "The address isn't confirmed yet, and no new confirmation email could be sent. "
                    + "Try again in an hour.");
        }

        var result = await SendSampleAsync(channel.Type, config, account.TimeZone, cancellationToken);

        if (result.Success && !channel.IsVerified)
        {
            channel.IsVerified = true;
            await channels.SaveAsync(cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// Sends a sample alert to a channel as typed, and saves nothing. An email address must be
    /// one this account has proved it owns. Anyone else is asked first, which happens only
    /// when the channel is added.
    /// </summary>
    public async Task<ChannelTestResponse> TestUnsavedAsync(
        ChannelRequest request, CancellationToken cancellationToken)
    {
        request = Normalize(request);
        await ChannelValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        var type = request.Type!.Value;
        var account = await RequirePlanAllowsAsync(type, cancellationToken);
        var config = ConfigFor(type, request);

        // There is no chat to try until it has been linked, which needs the channel to exist.
        if (type == AlertChannelType.Telegram)
        {
            return new ChannelTestResponse(false, "Add the channel first, then connect it to a Telegram chat.");
        }

        if (type == AlertChannelType.Email
            && !await channels.IsAccountEmailAsync(config.Email!, cancellationToken))
        {
            return new ChannelTestResponse(false, UnprovenAddressMessage);
        }

        return await SendSampleAsync(type, config, account.TimeZone, cancellationToken);
    }

    /// <summary>Anonymous: the signed token is the proof.</summary>
    public async Task<bool> VerifyAsync(VerifyChannelRequest request, CancellationToken cancellationToken)
    {
        if (protector.ReadVerificationToken(request.Token ?? "") is not { } token)
        {
            return false;
        }

        var channel = await channels.FindForVerificationAsync(token.ChannelId, cancellationToken);
        if (channel is not { Type: AlertChannelType.Email }
            // The address may have been changed since the link was sent.
            || !string.Equals(
                protector.Unprotect(channel.ConfigJson).Email, token.Email, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        channel.IsVerified = true;
        await channels.SaveAsync(cancellationToken);
        return true;
    }

    /// <summary>A fresh link for a Telegram channel, such as when the last one has expired.</summary>
    public async Task<ChannelResponse?> NewTelegramLinkAsync(Guid id, CancellationToken cancellationToken)
    {
        var channel = await channels.FindAsync(id, cancellationToken);
        if (channel is null)
        {
            return null;
        }

        if (channel.Type != AlertChannelType.Telegram)
        {
            throw Invalid("Type", "Only a Telegram channel has a link.");
        }

        RequireTelegram();
        await RequirePlanAllowsAsync(channel.Type, cancellationToken);
        channel.ConfigJson = protector.Protect(NewTelegramLink(protector.Unprotect(channel.ConfigJson)));
        await channels.SaveAsync(cancellationToken);

        return ToResponse(channel);
    }

    /// <summary>
    /// The channels a new monitor alerts when none are chosen: all of them. An account with
    /// none gets an email channel for its owner, so a first monitor is never silent.
    /// Call while holding the account lock.
    /// </summary>
    public async Task<IReadOnlyList<Guid>> DefaultChannelIdsAsync(CancellationToken cancellationToken)
    {
        var existing = await channels.ListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            return [.. existing.Select(c => c.Id)];
        }

        if (await channels.FindOwnerEmailAsync(cancellationToken) is not { } ownerEmail)
        {
            return [];
        }

        var channel = new AlertChannel
        {
            AccountId = AccountId,
            Type = AlertChannelType.Email,
            ConfigJson = protector.Protect(new ChannelConfig(Email: ownerEmail)),
            IsVerified = true,
        };
        channels.Add(channel);
        await channels.SaveAsync(cancellationToken);

        return [channel.Id];
    }

    /// <summary>The ids without repeats, once all of them are known to be this account's channels.</summary>
    public async Task<IReadOnlyList<Guid>> RequireOwnAsync(
        IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var own = (await channels.ListAsync(cancellationToken)).Select(c => c.Id).ToHashSet();

        return ids.All(own.Contains)
            ? [.. ids.Distinct()]
            : throw Invalid("ChannelIds", "One of these alert channels doesn't exist.");
    }

    private Guid AccountId =>
        tenant.AccountId ?? throw new InvalidOperationException("There is no current account.");

    private void RequireTelegram()
    {
        if (!telegram.IsConfigured)
        {
            throw Invalid("Type", "Telegram isn't set up on this server.");
        }
    }

    // The chat already linked, if any, keeps receiving alerts until another one is linked.
    private ChannelConfig NewTelegramLink(ChannelConfig config) => config with
    {
        LinkSecret = TelegramLink.NewSecret(),
        LinkExpiresAt = time.GetUtcNow() + TelegramLink.Lifetime,
    };

    private async Task<Account> RequirePlanAllowsAsync(AlertChannelType type, CancellationToken cancellationToken)
    {
        var account = await accounts.GetCurrentAsync(cancellationToken)
            ?? throw new InvalidOperationException("There is no current account.");

        if (!Plans.For(account.Plan).AllowsChannel(type))
        {
            throw new PlanLimitException($"Your plan doesn't include {type} alerts.");
        }

        return account;
    }

    // The email holds no text typed by the sender, so it can't be used to deliver a message.
    /// <returns>Whether an email was sent.</returns>
    private async Task<bool> SendConfirmationIfNeededAsync(
        AlertChannel channel, ChannelConfig config, CancellationToken cancellationToken)
    {
        if (channel.Type != AlertChannelType.Email || channel.IsVerified
            || !confirmations.TryAcquire(channel.AccountId, config.Email!))
        {
            return false;
        }

        var token = protector.CreateVerificationToken(channel.Id, config.Email!);
        var link = $"{links.AppBaseUrl.TrimEnd('/')}/verify-channel?token={Uri.EscapeDataString(token)}";

        try
        {
            await email.SendAsync(
                new EmailMessage(
                    config.Email!,
                    "Confirm PingWatch alerts to this address",
                    "A PingWatch user asked to send monitoring alerts to this address.\n"
                    + $"To agree, open this link within 24 hours: {link}\n"
                    + "If you weren't expecting this, ignore it. No alerts are sent unless you agree."),
                cancellationToken);
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The channel is saved, and a test sends the confirmation again.
            logger.LogError(exception, "Could not send the confirmation for channel {ChannelId}", channel.Id);
            return false;
        }
    }

    private async Task<ChannelTestResponse> SendSampleAsync(
        AlertChannelType type, ChannelConfig config, string? timeZone, CancellationToken cancellationToken)
    {
        try
        {
            await senders.Single(s => s.Type == type)
                .SendAsync(config, SampleMessage(timeZone), cancellationToken);
        }
        catch (AlertSendException exception)
        {
            return new ChannelTestResponse(false, exception.Message);
        }

        return new ChannelTestResponse(true, null);
    }

    private AlertMessage SampleMessage(string? timeZone)
    {
        var now = time.GetUtcNow();

        return new AlertMessage(
            AlertEvent.Test,
            new AlertMonitor(Guid.Empty, "Sample monitor", "https://example.com"),
            now,
            $"{links.AppBaseUrl.TrimEnd('/')}/app/channels",
            new AlertIncident(Guid.Empty, now, "This is a test. Nothing is down."), TimeZone: timeZone);
    }

    private ChannelResponse ToResponse(AlertChannel channel)
    {
        var config = protector.Unprotect(channel.ConfigJson);

        // Open only while the code is fresh. "start" is for a private chat, "startgroup" for adding the bot to a group.
        string? OpenLink(string parameter) =>
            telegram.IsConfigured && config.LinkSecret is not null && config.LinkExpiresAt > time.GetUtcNow()
                ? $"https://t.me/{telegram.BotUsername}?{parameter}={TelegramLink.Payload(channel.Id, config.LinkSecret)}"
                : null;

        return new ChannelResponse(
            channel.Id,
            channel.Type,
            config.Email,
            config.Url is null ? null : Mask(config.Url),
            !string.IsNullOrEmpty(config.Secret),
            channel.IsVerified,
            channel.SendReminders,
            config.ChatName,
            OpenLink("start"),
            OpenLink("startgroup"));
    }

    // Enough to tell two channels apart: the host and the last four characters.
    private static string Mask(string url)
    {
        var uri = new Uri(url);
        var tail = url.Length > 4 && uri.PathAndQuery.Length > 8 ? url[^4..] : "";

        return $"{uri.Scheme}://{uri.Authority}/…{tail}";
    }

    private static ChannelRequest Normalize(ChannelRequest request) => request with
    {
        Email = request.Email?.Trim(),
        Url = request.Url?.Trim(),
    };

    // Only the fields the type uses are kept. The request is already validated.
    private static ChannelConfig ConfigFor(AlertChannelType type, ChannelRequest request) => type switch
    {
        AlertChannelType.Email => new ChannelConfig(Email: request.Email),
        AlertChannelType.Webhook => new ChannelConfig(
            Url: request.Url, Secret: string.IsNullOrEmpty(request.Secret) ? null : request.Secret),
        AlertChannelType.Telegram => new ChannelConfig(),
        _ => new ChannelConfig(Url: request.Url),
    };

    private static ValidationException Invalid(string property, string message) =>
        new([new ValidationFailure(property, message)]);
} 
using FluentValidation;
using FluentValidation.Results;
using Microsoft.Extensions.Logging;
using PingWatch.Application.Auth;
using PingWatch.Application.Billing;
using PingWatch.Application.Email;
using PingWatch.Application.Monitors;
using PingWatch.Domain;

namespace PingWatch.Application.Accounts;

/// <summary>An empty or missing time zone means "not chosen".</summary>
public sealed record UpdateAccountRequest(string Name, string? TimeZone = null);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record DeleteAccountRequest(string Password);

/// <summary>Writes to the current tenant's account only.</summary>
public interface IAccountSettingsStore
{
    Task UpdateProfileAsync(string name, string? timeZone, CancellationToken cancellationToken);

    /// <summary>Removes the account and, through the database, everything it owns.</summary>
    Task DeleteAsync(CancellationToken cancellationToken);
}

/// <summary>What the signed-in owner changes about their own account.</summary>
public sealed class AccountSettingsService(
    IAccountReader accounts,
    IAccountSettingsStore store,
    IMonitorStore accountLock,
    IUserAccounts users,
    IRefreshTokenStore refreshTokens,
    IAccessTokenIssuer accessTokens,
    IEmailSender emailSender,
    ILogger<AccountSettingsService> logger)
{
    public const string RenewingSubscriptionMessage =
        "Your subscription would keep renewing. Cancel it first under Billing, "
        + "then delete your account.";

    public async Task UpdateProfileAsync(UpdateAccountRequest request, CancellationToken cancellationToken)
    {
        await UpdateAccountValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        await store.UpdateProfileAsync(
            request.Name.Trim(),
            string.IsNullOrEmpty(request.TimeZone) ? null : request.TimeZone,
            cancellationToken);
    }

    /// <summary>
    /// Ends every session, the caller's included, and returns a new one for the caller.
    /// </summary>
    public async Task<AuthSession> ChangePasswordAsync(
        Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        await ChangePasswordValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        // Changes the security stamp, which every older refresh token is bound to.
        if (!await users.ChangePasswordAsync(
                userId, request.CurrentPassword, request.NewPassword, cancellationToken))
        {
            throw Invalid(nameof(request.CurrentPassword), "That isn't your current password.");
        }

        var user = await RequireUserAsync(userId, cancellationToken);
        var session = new AuthSession(
            accessTokens.Issue(user), await refreshTokens.IssueAsync(user, cancellationToken));

        await TryNotifyAsync(
            user.Email,
            "Your PingWatch password was changed",
            "Your password was just changed. If this wasn't you, use \"Forgot your password?\" "
            + "on the sign-in page to take your account back.",
            cancellationToken);

        return session;
    }

    /// <summary>Permanent. There is no undo, apart from restoring a backup.</summary>
    public async Task DeleteAsync(
        Guid userId, DeleteAccountRequest request, CancellationToken cancellationToken)
    {
        await DeleteAccountValidator.Instance.ValidateAndThrowAsync(request, cancellationToken);

        var user = await RequireUserAsync(userId, cancellationToken);
        if (!await users.CheckPasswordAsync(userId, request.Password, cancellationToken))
        {
            throw Invalid(nameof(request.Password), "That isn't your password.");
        }

        // Billing events take the same lock, so a subscription can't start or resume
        // between the check and the delete.
        await accountLock.WithAccountLockAsync(
            async () =>
            {
                var account = await accounts.GetCurrentAsync(cancellationToken)
                    ?? throw new InvalidOperationException("There is no current account.");
                if (account.HasRenewingSubscription)
                {
                    throw new BillingException(BillingError.Conflict, RenewingSubscriptionMessage);
                }

                await store.DeleteAsync(cancellationToken);
                return true;
            },
            cancellationToken);

        logger.LogInformation("Account {AccountId} was deleted by its owner", user.AccountId);

        await TryNotifyAsync(
            user.Email,
            "Your PingWatch account was deleted",
            "Your account, its monitors and their history have been deleted. "
            + "Copies in backups are removed as the backups expire.",
            cancellationToken);
    }

    private async Task<AuthUser> RequireUserAsync(Guid userId, CancellationToken cancellationToken) =>
        await users.FindByIdAsync(userId, cancellationToken)
        ?? throw new InvalidOperationException($"User {userId} does not exist.");

    // The change has been made, so a mail outage must not make it look as if it failed.
    private async Task TryNotifyAsync(
        string to, string subject, string body, CancellationToken cancellationToken)
    {
        try
        {
            await emailSender.SendAsync(new EmailMessage(to, subject, body), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Failed to send email: {Subject}", subject);
        }
    }

    private static ValidationException Invalid(string property, string message) =>
        new([new ValidationFailure(property, message)]);
}

internal sealed class UpdateAccountValidator : AbstractValidator<UpdateAccountRequest>
{
    public static readonly UpdateAccountValidator Instance = new();

    private UpdateAccountValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.TimeZone)
            .Must(id => TimeZones.Find(id) is not null)
            .When(x => !string.IsNullOrEmpty(x.TimeZone))
            .WithMessage("Choose a time zone from the list.");
    }
}

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordRequest>
{
    public static readonly ChangePasswordValidator Instance = new();

    private ChangePasswordValidator()
    {
        // The length cap limits the work the password hasher can be made to do.
        RuleFor(x => x.CurrentPassword).NotEmpty().MaximumLength(PasswordRules.MaxLength);
        RuleFor(x => x.NewPassword).NewPassword();
    }
}

internal sealed class DeleteAccountValidator : AbstractValidator<DeleteAccountRequest>
{
    public static readonly DeleteAccountValidator Instance = new();

    private DeleteAccountValidator() =>
        RuleFor(x => x.Password).NotEmpty().MaximumLength(PasswordRules.MaxLength);
}
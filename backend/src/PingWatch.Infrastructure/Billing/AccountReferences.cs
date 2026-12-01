using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using PingWatch.Application.Billing;

namespace PingWatch.Infrastructure.Billing;

/// <summary>
/// The account id, encrypted and signed with Data Protection. It has no expiry because a
/// subscription keeps it for life; once an account is linked, its subscription id is used instead.
/// </summary>
internal sealed class AccountReferences(IDataProtectionProvider provider) : IAccountReferences
{
    private readonly IDataProtector _protector = provider.CreateProtector("PingWatch.Billing.Account.v1");

    public string Create(Guid accountId) => _protector.Protect(accountId.ToString("N"));

    public Guid? Read(string reference)
    {
        try
        {
            return Guid.TryParseExact(_protector.Unprotect(reference), "N", out var id) ? id : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}

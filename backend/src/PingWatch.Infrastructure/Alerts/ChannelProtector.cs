using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using PingWatch.Application.Alerts;

namespace PingWatch.Infrastructure.Alerts;

internal sealed class ChannelProtector(IDataProtectionProvider provider) : IChannelProtector
{
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromHours(24);

    // Separate purposes: a link token can't be passed off as channel settings, or the reverse.
    private readonly IDataProtector _config = provider.CreateProtector("PingWatch.AlertChannel.Config.v1");

    private readonly ITimeLimitedDataProtector _links = provider
        .CreateProtector("PingWatch.AlertChannel.Confirmation.v1")
        .ToTimeLimitedDataProtector();

    public string Protect(ChannelConfig config) => _config.Protect(JsonSerializer.Serialize(config));

    public ChannelConfig Unprotect(string protectedConfig) =>
        JsonSerializer.Deserialize<ChannelConfig>(_config.Unprotect(protectedConfig))!;

    public string CreateVerificationToken(Guid channelId, string email) =>
        _links.Protect($"{channelId:N}|{email}", LinkLifetime);

    public (Guid ChannelId, string Email)? ReadVerificationToken(string token)
    {
        try
        {
            // Only we can produce a token that decrypts, so its shape can be trusted.
            var parts = _links.Unprotect(token).Split('|', 2);
            return (Guid.Parse(parts[0]), parts[1]);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
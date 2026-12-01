using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Infrastructure.Checks;
using System.Security.Cryptography.X509Certificates;

namespace PingWatch.Infrastructure.Alerts;

public static class AlertingRegistration
{
    public const string KeysPathSetting = "DataProtection:KeysPath";

    /// <summary>A PFX file with a private key, which encrypts the key files.</summary>
    public const string CertificatePathSetting = "DataProtection:CertificatePath";

    public const string CertificatePasswordSetting = "DataProtection:CertificatePassword";

    /// <summary>
    /// The API encrypts channel settings and the worker decrypts them, so both must use the same
    /// application name and the same key folder. Without a configured folder, .NET uses the
    /// user's profile, which two processes share on a developer machine but not in containers.
    /// </summary>
    public static IServiceCollection AddChannelProtection(
        this IServiceCollection services, IConfiguration configuration, bool isDevelopment)
    {
        var keysPath = configuration[KeysPathSetting];
        var protection = services.AddDataProtection().SetApplicationName("PingWatch");

        if (!string.IsNullOrWhiteSpace(keysPath))
        {
            protection.PersistKeysToFileSystem(new DirectoryInfo(keysPath));
        }
        else if (!isDevelopment)
        {
            // Lost keys would make every saved channel unreadable, so refuse to start.
            throw new InvalidOperationException(
                $"{KeysPathSetting} must name a folder that the API and worker share and that survives restarts.");
        }

        if (configuration[CertificatePathSetting] is { Length: > 0 } certificatePath)
        {
            if (!File.Exists(certificatePath))
            {
                throw new InvalidOperationException(
                    $"{CertificatePathSetting}: there is no certificate file at {certificatePath}.");
            }

            var certificate = X509CertificateLoader.LoadPkcs12FromFile(
                certificatePath, configuration[CertificatePasswordSetting]);
            protection.ProtectKeysWithCertificate(certificate);
        }
        else if (!isDevelopment)
        {
            // Without it, anyone who can read the key folder can decrypt every saved channel.
            throw new InvalidOperationException(
                $"{CertificatePathSetting} must name a certificate (PFX file) that encrypts the keys.");
        }

        services.AddSingleton<IChannelProtector, ChannelProtector>();
        return services;
    }

    /// <summary>A sender for each channel type in use. Email also needs an IEmailSender.</summary>
    public static IServiceCollection AddAlertSenders(this IServiceCollection services)
    {
        services.AddSsrfGuard();

        services
            .AddHttpClient(AlertHttp.ClientName, client => client.Timeout = AlertHttp.Timeout)
            .ConfigurePrimaryHttpMessageHandler(
                provider => AlertHttp.CreateHandler(provider.GetRequiredService<SsrfGuard>()))
            // Webhook URLs are secrets, so they must not reach the logs.
            .RemoveAllLoggers();

        services.AddTransient<IAlertSender, EmailAlertSender>();
        services.AddTransient<IAlertSender, WebhookAlertSender>();
        services.AddTransient<IAlertSender, SlackAlertSender>();
        services.AddTransient<IAlertSender, DiscordAlertSender>();
        services.AddTransient<IAlertSender, TeamsAlertSender>();        

        return services;
    }
}
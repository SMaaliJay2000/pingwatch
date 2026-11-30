using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Alerts;
using PingWatch.Infrastructure.Checks;

namespace PingWatch.Infrastructure.Alerts;

public static class AlertingRegistration
{
    public const string KeysPathSetting = "DataProtection:KeysPath";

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

        services.AddSingleton<IChannelProtector, ChannelProtector>();
        return services;
    }

    /// <summary>The four senders. Email also needs an IEmailSender.</summary>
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

        return services;
    }
}
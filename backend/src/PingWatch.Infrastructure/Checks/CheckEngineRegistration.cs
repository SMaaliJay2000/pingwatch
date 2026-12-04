using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using PingWatch.Application.Checks;
using PingWatch.Application.Alerts;
using PingWatch.Infrastructure.Alerts;

namespace PingWatch.Infrastructure.Checks;

public static class CheckEngineRegistration
{
    public static IServiceCollection AddCheckEngine(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        // services.AddSingleton<IDnsResolver, SystemDnsResolver>();
        // services.AddSingleton(provider => new SsrfGuard(provider.GetRequiredService<IDnsResolver>()));
        services.AddSsrfGuard();
        services.AddOptions<CheckLimitOptions>();
        services.AddSingleton<TargetRateLimiter>();
        services.AddSingleton<CheckConnector>();

        // Each check sets its own timeout. The factory's loggers are off: URLs can contain secrets.
        services
            .AddHttpClient(HttpCheckRunner.ClientName, client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(
                provider => CheckHttpHandler.Create(provider.GetRequiredService<CheckConnector>()))
            .RemoveAllLoggers();

        services.AddTransient<ICheckRunner, HttpCheckRunner>();
        services.AddTransient<ICheckRunner, KeywordCheckRunner>();
        services.AddTransient<ICheckRunner, TcpCheckRunner>();
        services.AddTransient<ICheckRunner, SslCheckRunner>();
        services.AddTransient<ICheckRunner, HeartbeatCheckRunner>();

        services.AddCheckRecording();
        services.AddScoped<IRollupStore, RollupStore>();

        return services;
    }

    /// <summary>
    /// What it takes to record a result and queue its alerts: for the worker's checks,
    /// and for the heartbeat pings the API receives.
    /// </summary>
    public static IServiceCollection AddCheckRecording(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddOptions<CheckLimitOptions>();
        services.TryAddSingleton<IDomainEventPublisher, LoggingEventPublisher>();
        services.AddScoped<ICheckStore, CheckStore>();
        services.AddScoped<IAlertStore, AlertStore>();
        services.AddScoped<AlertPlanner>();
        services.AddScoped<CheckResultProcessor>();

        return services;
    }

    /// <summary>Shared by checks and alert delivery. Safe to call twice.</summary>
    public static IServiceCollection AddSsrfGuard(this IServiceCollection services)
    {
        services.TryAddSingleton<IDnsResolver, SystemDnsResolver>();
        services.TryAddSingleton(provider => new SsrfGuard(provider.GetRequiredService<IDnsResolver>()));

        return services;
    }
}

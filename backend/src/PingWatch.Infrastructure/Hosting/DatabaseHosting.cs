using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using PingWatch.Infrastructure.Persistence;

namespace PingWatch.Infrastructure.Hosting;

public static class DatabaseHosting
{
    /// <summary>When true, the API brings the database up to date before it takes requests.</summary>
    public const string MigrateOnStartupSetting = "Database:MigrateOnStartup";

    private static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(3);

    public static IHealthChecksBuilder AddDatabaseCheck(this IHealthChecksBuilder checks) =>
        checks.AddCheck<DatabaseHealthCheck>("database", timeout: CheckTimeout);

    /// <summary>For one instance at a time. It must finish before the app starts listening.</summary>
    public static async Task MigrateDatabaseAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PingWatchDbContext>()
            .Database.MigrateAsync(cancellationToken);
    }

    private sealed class DatabaseHealthCheck(PingWatchDbContext db) : IHealthCheck
    {
        public async Task<HealthCheckResult> CheckHealthAsync(
            HealthCheckContext context, CancellationToken cancellationToken = default) =>
            await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("The database can't be reached.");
    }
}
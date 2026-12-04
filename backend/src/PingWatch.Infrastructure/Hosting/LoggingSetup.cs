using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;
using Serilog.Formatting.Compact;

namespace PingWatch.Infrastructure.Hosting;

/// <summary>Serilog for both processes: readable in development, JSON lines elsewhere.</summary>
public static class LoggingSetup
{
    /// <summary>Optional. A file such as /logs/api-.log; Serilog adds the date.</summary>
    public const string FilePathSetting = "LogFile:Path";

    private const int FilesKept = 14;
    private const long FileSizeLimit = 100 * 1024 * 1024;

    public static IHostApplicationBuilder AddPingWatchLogging(
        this IHostApplicationBuilder builder, string application)
    {
        builder.Services.AddSerilog(
            (_, log) =>
            {
                log.MinimumLevel.Information()
                    // Framework chatter, and one line per outgoing check, would bury everything else.
                    .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                    .MinimumLevel.Override("Microsoft.Hosting.Lifetime", LogEventLevel.Information)
                    .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
                    // A "Serilog" section in the settings can change any of the above.
                    .ReadFrom.Configuration(builder.Configuration)
                    .Enrich.FromLogContext()
                    // After the context, which is where the request's path comes from.
                    .Enrich.With<HideHeartbeatTokens>()
                    .Enrich.WithProperty("Application", application);

                if (builder.Environment.IsDevelopment())
                {
                    log.WriteTo.Console();
                }
                else
                {
                    log.WriteTo.Console(new RenderedCompactJsonFormatter());
                }

                if (builder.Configuration[FilePathSetting] is { Length: > 0 } path)
                {
                    log.WriteTo.File(
                        new RenderedCompactJsonFormatter(),
                        path,
                        rollingInterval: RollingInterval.Day,
                        retainedFileCountLimit: FilesKept,
                        fileSizeLimitBytes: FileSizeLimit,
                        rollOnFileSizeLimit: true);
                }
            },
            // No process-wide logger, so several hosts can live in one process, as in tests.
            preserveStaticLogger: true);

        return builder;
    }

    /// <summary>One line per request. It logs the path only: query strings can carry tokens.</summary>
    public static IApplicationBuilder UsePingWatchRequestLogging(this IApplicationBuilder app) =>
        app.UseSerilogRequestLogging(options =>
        {
            // Without this it writes to the static logger, which is never set up here.
            options.Logger = app.ApplicationServices.GetRequiredService<Serilog.ILogger>();
            options.GetLevel = RequestLevel;
        });

    /// <summary>
    /// How loudly to log a finished request. Health probes arrive every few seconds, so
    /// only failing ones are worth a line.
    /// </summary>
    public static LogEventLevel RequestLevel(HttpContext context, double elapsedMs, Exception? exception)
    {
        if (exception is not null || context.Response.StatusCode >= 500)
        {
            return LogEventLevel.Error;
        }

        return context.Request.Path.StartsWithSegments("/health")
            ? LogEventLevel.Verbose
            : LogEventLevel.Information;
    }
}
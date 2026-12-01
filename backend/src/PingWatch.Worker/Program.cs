using System.Threading.Channels;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using PingWatch.Application.Checks;
using PingWatch.Infrastructure;
using PingWatch.Infrastructure.Checks;
using PingWatch.Worker;
using PingWatch.Application.Alerts;
using PingWatch.Application.Auth;
using PingWatch.Infrastructure.Alerts;
using PingWatch.Infrastructure.Email;
using PingWatch.Infrastructure.Hosting;

// A web host only so the health endpoints can be served.
var builder = WebApplication.CreateBuilder(args);

builder.AddPingWatchLogging("worker");

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");

var appBaseUrl = builder.Configuration["App:BaseUrl"]
    ?? throw new InvalidOperationException("App:BaseUrl is not configured.");
var smtp = builder.Configuration.GetSection("Smtp").Get<SmtpOptions>()
    ?? throw new InvalidOperationException("Smtp is not configured.");

builder.Services.AddInfrastructure(connectionString)
    .AddCheckEngine()
    .AddSmtpEmail(smtp)
    .AddAlertSenders()
    .AddChannelProtection(builder.Configuration, builder.Environment.IsDevelopment());

// Alerts link to the web app.
builder.Services.AddSingleton(new AuthLinkOptions(appBaseUrl));

builder.Services.AddOptions<WorkerOptions>()
    .BindConfiguration(WorkerOptions.Section)
    .Validate(o => o.Concurrency is >= 1 and <= 1000, "Worker:Concurrency must be between 1 and 1000.")
    .ValidateOnStart();

builder.Services.AddOptions<CheckLimitOptions>()
    .BindConfiguration(CheckLimitOptions.Section)
    .Validate(
        o => o.PerHostPerMinute >= 1 && o.PerAddressPerMinute >= 1,
        "CheckLimits values must be at least 1.")
    .ValidateOnStart();

builder.Services.AddSingleton(provider => Channel.CreateBounded<CheckJob>(
    provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<WorkerOptions>>().Value.Concurrency));
builder.Services.AddSingleton<SchedulerHealth>();

// Who to email if the scheduler stops. Optional.
builder.Services.AddSingleton(new MonitoringOptions(builder.Configuration["Monitoring:AlertEmail"]));

builder.Services.AddSingleton<IDomainEventPublisher, LoggingEventPublisher>();
builder.Services.AddScoped<CheckResultProcessor>();
builder.Services.AddScoped<CheckExecutor>();
builder.Services.AddScoped<RollupJob>();
builder.Services.AddScoped<AlertPlanner>();
builder.Services.AddScoped<AlertDeliveryProcessor>();

builder.Services.AddHostedService<RollupService>();
builder.Services.AddHostedService<SchedulerService>();
builder.Services.AddHostedService<CheckConsumerService>();
builder.Services.AddHostedService<SchedulerWatchdog>();
builder.Services.AddHostedService<AlertDispatcherService>();

builder.Services.AddHealthChecks().AddCheck<SchedulerHealthCheck>("scheduler");

var app = builder.Build();

// Live: the process responds. Ready: the scheduler is also doing its job.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready");

app.Run();

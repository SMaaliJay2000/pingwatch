using System.Text.Json;
using System.Text.Json.Serialization;
using PingWatch.Api;
using PingWatch.Api.Auth;
using PingWatch.Application.Accounts;
using PingWatch.Application.Auth;
using PingWatch.Infrastructure;
using PingWatch.Infrastructure.Email;
using PingWatch.Application.Monitors;
using PingWatch.Application.Alerts;
using PingWatch.Infrastructure.Alerts;
using PingWatch.Api.Controllers;
using PingWatch.Application.StatusPages;
using PingWatch.Application.Billing;
using PingWatch.Infrastructure.Billing;
using PingWatch.Infrastructure.Hosting;
using PingWatch.Infrastructure.Checks;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.AddPingWatchLogging("api");

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'Default' is not configured.");
var appBaseUrl = builder.Configuration["App:BaseUrl"]
    ?? throw new InvalidOperationException("App:BaseUrl is not configured.");
var smtp = builder.Configuration.GetSection("Smtp").Get<SmtpOptions>()
    ?? throw new InvalidOperationException("Smtp is not configured.");

// Auth goes first: it registers the tenant context that AddInfrastructure would otherwise default.
builder.Services.AddPingWatchAuth(builder.Configuration);
builder.Services.AddInfrastructure(connectionString)
    .AddAccountServices()
    // For heartbeat pings: they are recorded, and can raise alerts, like the worker's checks.
    .AddCheckRecording()
    .AddSmtpEmail(smtp)
    // The API sends test alerts itself, and encrypts the settings the worker reads.
    .AddAlertSenders()
    .AddChannelProtection(builder.Configuration, builder.Environment.IsDevelopment())
    .AddPaddleBilling(builder.Configuration);

builder.Services.AddSingleton(new AuthLinkOptions(appBaseUrl));
builder.Services.AddSingleton(new CustomDomainOptions(new Uri(appBaseUrl).Host));
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<AccountService>();
builder.Services.AddScoped<AccountSettingsService>();
builder.Services.AddScoped<MonitorService>();
builder.Services.AddScoped<MonitorReportService>();
builder.Services.AddScoped<ChannelService>();
builder.Services.AddScoped<StatusPageService>();
builder.Services.AddScoped<PublicStatusService>();
builder.Services.AddScoped<BillingService>();
builder.Services.AddScoped<BillingWebhookService>();
builder.Services.AddSingleton(TimeProvider.System);

builder.Services
    .AddControllers(options => options.Filters.Add<ApiExceptionFilter>())
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(
        // Names only: a number would slip through as an undefined enum value.
        new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, 
    allowIntegerValues: false)));
builder.Services.AddProblemDetails();

// Only the web app's own origin may call the API from a browser, and it may send the refresh cookie.
var webOrigin = new Uri(appBaseUrl).GetLeftPart(UriPartial.Authority);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(webOrigin)
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

// One entry per page, whatever query string is added, so a visitor can't skip the cache.
builder.Services.AddOutputCache(options => options.AddPolicy(PublicStatusController.CachePolicy, policy => policy
    .Expire(TimeSpan.FromSeconds(30))
    .SetVaryByQuery(Array.Empty<string>())));

builder.Services.AddOpenApi();

builder.Services.AddHealthChecks().AddDatabaseCheck();

var app = builder.Build();

if (app.Configuration.GetValue<bool>(DatabaseHosting.MigrateOnStartupSetting))
{
    await app.Services.MigrateDatabaseAsync();
}

// First, so that everything after it sees the visitor's address, not the proxy's.
app.UseTrustedProxy(app.Configuration);

app.UsePingWatchRequestLogging();

app.UseExceptionHandler();

app.UseStatusCodePages();

// Before authentication and rate limiting: preflights carry no token, and the web app
// must be able to read a 401 or 429.
app.UseCors();

app.UseAuthentication();

// After authentication, so a limit can be per account.
app.UseRateLimiter();

app.UseAuthorization();

// After CORS and authorization, as the middleware requires.
app.UseOutputCache();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();
}

app.MapControllers();

// Live: the process answers. Ready: it can also reach the database.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();

app.MapHealthChecks("/health/ready").AllowAnonymous();

app.Run();

// Exposed so WebApplicationFactory<Program> can boot the API in integration tests.
public partial class Program;

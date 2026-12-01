using System.Net.Http.Headers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PingWatch.Application.Billing;

namespace PingWatch.Infrastructure.Billing;

public static class BillingRegistration
{
    /// <summary>Needs Data Protection and IAccountReader, which the API registers.</summary>
    public static IServiceCollection AddPaddleBilling(
        this IServiceCollection services, IConfiguration configuration)
    {
        var options = configuration.GetSection(PaddleOptions.Section).Get<PaddleOptions>()
            ?? new PaddleOptions();
        options.Validate();

        services.AddSingleton(options);
        services.AddHttpClient(PaddleBillingProvider.ClientName, client =>
        {
            client.BaseAddress = options.ApiBaseUrl;
            client.Timeout = TimeSpan.FromSeconds(20);
            if (options.IsConfigured)
            {
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", options.ApiKey);
            }
        });
        services.AddSingleton<IBillingProvider, PaddleBillingProvider>();
        services.AddSingleton<IAccountReferences, AccountReferences>();
        services.AddScoped<IBillingStore, BillingStore>();

        return services;
    }
}
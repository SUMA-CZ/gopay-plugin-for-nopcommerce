using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Infrastructure;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Web.Framework.Infrastructure.Extensions;

namespace Nop.Plugin.Payments.GoPay.Infrastructure;

/// <summary>
/// Represents the object for the configuring services on application startup
/// </summary>
public class NopStartup : INopStartup
{
    /// <summary>
    /// Add and configure any of the middleware
    /// </summary>
    /// <param name="services">Collection of service descriptors</param>
    /// <param name="configuration">Configuration of the application</param>
    public void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        //GoPay client
        services.AddHttpClient<GoPayHttpClient>().WithProxy();
        services.AddSingleton<GoPayTokenCache>();
        services.AddScoped<GoPayExchangeRecorder>();
        services.AddScoped<IGoPayExchangeRecorder>(provider => provider.GetRequiredService<GoPayExchangeRecorder>());

        //storage
        services.AddScoped<GoPayAccountStateService>();
        services.AddScoped<GoPayAlertRecordService>();
        services.AddScoped<GoPayClaimService>();
        services.AddScoped<GoPayEventRecordService>();
        services.AddScoped<GoPayPaymentRecordService>();
        services.AddScoped<GoPayRefundRecordService>();

        //order sync
        services.AddScoped<GoPayAlertMessageService>();
        services.AddScoped<GoPayAlertService>();
        services.AddScoped<GoPayCancellationService>();
        services.AddScoped<GoPayCheckoutService>();
        services.AddScoped<GoPayCurrencyService>();
        services.AddScoped<GoPayEventService>();
        services.AddScoped<GoPayLocaleService>();
        services.AddScoped<GoPayNoteService>();
        services.AddScoped<GoPayOrderOpenedService>();
        services.AddScoped<GoPayPayAgainService>();
        services.AddScoped<GoPayPaymentService>();
        services.AddScoped<GoPayRefundService>();
        services.AddScoped<GoPaySettingsProvider>();
        services.AddScoped<GoPaySynchronizer>();

        //shop and admin
        services.AddScoped<GoPayAdminModelFactory>();
        services.AddScoped<GoPayPublicModelFactory>();
    }

    /// <summary>
    /// Configure the using of added middleware
    /// </summary>
    /// <param name="application">Builder for configuring an application's request pipeline</param>
    public void Configure(IApplicationBuilder application)
    {
    }

    /// <summary>
    /// Gets order of this startup configuration implementation
    /// </summary>
    public int Order => 3000;
}

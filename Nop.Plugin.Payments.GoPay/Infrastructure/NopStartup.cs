using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Infrastructure;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Checklist;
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
        services.AddSingleton<GoPayWebhookKeyCache>();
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
        services.AddScoped<GoPayRefundButtonService>();
        services.AddScoped<GoPayRefundNoticeService>();
        services.AddScoped<GoPayRefundService>();
        services.AddScoped<GoPaySettingsProvider>();
        services.AddScoped<GoPaySynchronizer>();
        services.AddScoped<GoPayWebhookService>();
        services.AddScoped<GoPayWidgetService>();

        //checklist: every known way to set the plugin or the shop up wrongly is an item
        services.AddScoped<IGoPayChecklistItem, AlertChannelsChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, AutoCancelChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, CredentialsChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, CurrencyChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, EventLogTaskChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, HttpsChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, PaymentMethodChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, RePostChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, RecentAlertsChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, SharedAccountChecklistItem>();
        services.AddScoped<IGoPayChecklistItem, SignalsChecklistItem>();
        services.AddScoped<GoPayChecklistService>();

        //shop and admin
        services.AddScoped<GoPayAdminModelFactory>();
        services.AddScoped<GoPayPublicModelFactory>();

        //nopCommerce's "Refund" and "Partial refund" of a GoPay order only request the refund (see GoPayOrderProcessingProxy)
        GoPayOrderProcessingProxy.Register(services);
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

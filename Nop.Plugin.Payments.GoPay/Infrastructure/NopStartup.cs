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

        //checklist: every known way to set the plugin or the shop up wrongly is an item. Items are registered through a factory:
        //nopCommerce's system warnings report an interface registered more than once by a plugin as overridden
        AddChecklistItem<AlertChannelsChecklistItem>(services);
        AddChecklistItem<AutoCancelChecklistItem>(services);
        AddChecklistItem<CredentialsChecklistItem>(services);
        AddChecklistItem<CurrencyChecklistItem>(services);
        AddChecklistItem<EventLogTaskChecklistItem>(services);
        AddChecklistItem<HttpsChecklistItem>(services);
        AddChecklistItem<PaymentMethodChecklistItem>(services);
        AddChecklistItem<RePostChecklistItem>(services);
        AddChecklistItem<RecentAlertsChecklistItem>(services);
        AddChecklistItem<SharedAccountChecklistItem>(services);
        AddChecklistItem<SignalsChecklistItem>(services);
        services.AddScoped<GoPayChecklistService>();

        //shop and admin
        services.AddScoped<GoPayAdminModelFactory>();
        services.AddScoped<GoPayPublicModelFactory>();

        //nopCommerce's "Refund" and "Partial refund" of a GoPay order only request the refund (see GoPayOrderProcessingProxy)
        GoPayOrderProcessingProxy.Register(services);
    }

    /// <summary>
    /// Register a checklist item as an implementation of <see cref="IGoPayChecklistItem"/>
    /// </summary>
    /// <typeparam name="TItem">Checklist item type</typeparam>
    /// <param name="services">Collection of service descriptors</param>
    private static void AddChecklistItem<TItem>(IServiceCollection services) where TItem : class, IGoPayChecklistItem
    {
        services.AddScoped<IGoPayChecklistItem>(provider => ActivatorUtilities.CreateInstance<TItem>(provider));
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

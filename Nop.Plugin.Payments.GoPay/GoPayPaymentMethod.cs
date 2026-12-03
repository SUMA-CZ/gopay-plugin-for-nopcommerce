using Microsoft.AspNetCore.Http;
using Nop.Core;
using Nop.Core.Domain.Cms;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Components;
using Nop.Plugin.Payments.GoPay.Components.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Cms;
using Nop.Services.Configuration;
using Nop.Services.Logging;
using Nop.Services.Payments;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Framework.Mvc.Routing;

namespace Nop.Plugin.Payments.GoPay;

/// <summary>
/// Represents the GoPay payment method. The class only passes the calls of nopCommerce on to the services of the plugin
/// </summary>
public class GoPayPaymentMethod : BasePlugin, IPaymentMethod, IWidgetPlugin
{
    #region Fields

    private readonly GoPayAlertMessageService _alertMessageService;
    private readonly GoPayCheckoutService _checkoutService;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPayAgainService _payAgainService;
    private readonly GoPayPaymentService _paymentService;
    private readonly GoPayRefundService _refundService;
    private readonly GoPayWidgetService _widgetService;
    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly ILogger _logger;
    private readonly INopUrlHelper _nopUrlHelper;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IStoreContext _storeContext;
    private readonly PaymentSettings _paymentSettings;
    private readonly WidgetSettings _widgetSettings;

    #endregion

    #region Ctor

    public GoPayPaymentMethod(GoPayAlertMessageService alertMessageService,
        GoPayCheckoutService checkoutService,
        GoPayLocaleService localeService,
        GoPayPayAgainService payAgainService,
        GoPayPaymentService paymentService,
        GoPayRefundService refundService,
        GoPayWidgetService widgetService,
        IHttpContextAccessor httpContextAccessor,
        ILogger logger,
        INopUrlHelper nopUrlHelper,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IStoreContext storeContext,
        PaymentSettings paymentSettings,
        WidgetSettings widgetSettings)
    {
        _alertMessageService = alertMessageService;
        _checkoutService = checkoutService;
        _localeService = localeService;
        _payAgainService = payAgainService;
        _paymentService = paymentService;
        _refundService = refundService;
        _widgetService = widgetService;
        _httpContextAccessor = httpContextAccessor;
        _logger = logger;
        _nopUrlHelper = nopUrlHelper;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _storeContext = storeContext;
        _paymentSettings = paymentSettings;
        _widgetSettings = widgetSettings;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Write an error to the system log; a failure to write it is ignored
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogErrorAsync(string message, Exception exception)
    {
        try
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} {message}", exception);
        }
        catch
        {
            //ignored
        }
    }

    /// <summary>
    /// Write the friendly name the merchant gave the plugin back to plugin.json. nopCommerce keeps it ("Friendly name" in the
    /// "Edit" window of the plugin and in the list of payment methods) only in plugin.json, and an update replaces that file
    /// with the one of the zip. The names per language are locale resources, which an update does not touch
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task RestoreFriendlyNameAsync()
    {
        var name = await _settingService.GetSettingByKeyAsync<string>(GoPayDefaults.FriendlyNameSettingKey);
        if (PluginDescriptor is null || string.IsNullOrWhiteSpace(name) || name == PluginDescriptor.FriendlyName)
            return;

        PluginDescriptor.FriendlyName = name;
        try
        {
            PluginDescriptor.Save();
        }
        catch (Exception exception)
        {
            //the shop starts anyway; the name applies until the next restart
            await LogErrorAsync($"The friendly name '{name}' could not be written to plugin.json. {exception.Message}", exception);
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Process a payment
    /// </summary>
    /// <param name="processPaymentRequest">Payment info required for an order processing</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the process payment result
    /// </returns>
    public async Task<ProcessPaymentResult> ProcessPaymentAsync(ProcessPaymentRequest processPaymentRequest)
    {
        //the order is placed as unpaid; the payment is created after that, in PostProcessPaymentAsync.
        //nopCommerce asks whether the option is offered only while it lists the options: since then the customer can have changed
        //the currency, and an order in a currency that cannot be charged could never be paid
        var result = new ProcessPaymentResult();
        if (await _checkoutService.HidePaymentMethodAsync(null))
            result.AddError(await _checkoutService.GetNotAvailableTextAsync());

        return result;
    }

    /// <summary>
    /// Post process payment (used by payment gateways that require redirecting to a third-party URL)
    /// </summary>
    /// <param name="postProcessPaymentRequest">Payment info required for an order processing</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task PostProcessPaymentAsync(PostProcessPaymentRequest postProcessPaymentRequest)
    {
        //this method must never throw: the order is placed already and nopCommerce would show the exception text to the customer
        string redirectUrl = null;
        try
        {
            redirectUrl = (await _paymentService.StartAsync(postProcessPaymentRequest.Order))?.RedirectUrl;
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The payment of the order {postProcessPaymentRequest?.Order?.CustomOrderNumber} could not be started. {exception.Message}", exception);
        }

        try
        {
            //without a payment the customer goes to the "payment failed" page, from where the order can be paid again
            if (string.IsNullOrEmpty(redirectUrl))
                redirectUrl = _nopUrlHelper.RouteUrl(GoPayDefaults.Route.PaymentFailed, new { orderId = postProcessPaymentRequest.Order.Id });

            _httpContextAccessor.HttpContext.Response.Redirect(redirectUrl);
        }
        catch (Exception exception)
        {
            //nothing more can be done; nopCommerce shows the "order completed" page or the order details
            await LogErrorAsync($"The customer could not be redirected after the order {postProcessPaymentRequest?.Order?.CustomOrderNumber} was placed. {exception.Message}", exception);
        }
    }

    /// <summary>
    /// Returns a value indicating whether payment method should be hidden during checkout
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true - hide; false - display.
    /// </returns>
    public async Task<bool> HidePaymentMethodAsync(IList<ShoppingCartItem> cart)
    {
        return await _checkoutService.HidePaymentMethodAsync(cart);
    }

    /// <summary>
    /// Gets additional handling fee
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the additional handling fee
    /// </returns>
    public async Task<decimal> GetAdditionalHandlingFeeAsync(IList<ShoppingCartItem> cart)
    {
        return await _checkoutService.GetAdditionalHandlingFeeAsync(cart);
    }

    /// <summary>
    /// Captures payment
    /// </summary>
    /// <param name="capturePaymentRequest">Capture payment request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the capture payment result
    /// </returns>
    public Task<CapturePaymentResult> CaptureAsync(CapturePaymentRequest capturePaymentRequest)
    {
        return Task.FromResult(new CapturePaymentResult { Errors = new[] { "Capture method not supported" } });
    }

    /// <summary>
    /// Refunds a payment
    /// </summary>
    /// <param name="refundPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public async Task<RefundPaymentResult> RefundAsync(RefundPaymentRequest refundPaymentRequest)
    {
        //nopCommerce's own refund comes here only when another plugin replaced the plugin's proxy of the order processing service
        //(see GoPayOrderProcessingProxy), or code calls the payment method directly. GoPay only accepts a refund request and settles
        //it later, so the result always carries the message as an "error": the caller then leaves the order as it is, and the status
        //check records the refund once GoPay confirms it
        return await _refundService.RequestAsync(refundPaymentRequest);
    }

    /// <summary>
    /// Voids a payment
    /// </summary>
    /// <param name="voidPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<VoidPaymentResult> VoidAsync(VoidPaymentRequest voidPaymentRequest)
    {
        return Task.FromResult(new VoidPaymentResult { Errors = new[] { "Void method not supported" } });
    }

    /// <summary>
    /// Process recurring payment
    /// </summary>
    /// <param name="processPaymentRequest">Payment info required for an order processing</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the process payment result
    /// </returns>
    public Task<ProcessPaymentResult> ProcessRecurringPaymentAsync(ProcessPaymentRequest processPaymentRequest)
    {
        return Task.FromResult(new ProcessPaymentResult { Errors = new[] { "Recurring payment not supported" } });
    }

    /// <summary>
    /// Cancels a recurring payment
    /// </summary>
    /// <param name="cancelPaymentRequest">Request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public Task<CancelRecurringPaymentResult> CancelRecurringPaymentAsync(CancelRecurringPaymentRequest cancelPaymentRequest)
    {
        return Task.FromResult(new CancelRecurringPaymentResult { Errors = new[] { "Recurring payment not supported" } });
    }

    /// <summary>
    /// Gets a value indicating whether customers can complete a payment after order is placed but not completed (for redirection payment methods).
    /// nopCommerce asks only for its own order page of the customer, which shows an order in every store of the shop:
    /// the order is paid again only in the store it was placed in (MS-2)
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    public async Task<bool> CanRePostProcessPaymentAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        if ((await _storeContext.GetCurrentStoreAsync())?.Id != order.StoreId)
            return false;

        return await _payAgainService.CanPayAsync(order);
    }

    /// <summary>
    /// Validate payment form
    /// </summary>
    /// <param name="form">The parsed form values</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the list of validating errors
    /// </returns>
    public Task<IList<string>> ValidatePaymentFormAsync(IFormCollection form)
    {
        return Task.FromResult<IList<string>>(new List<string>());
    }

    /// <summary>
    /// Get payment information
    /// </summary>
    /// <param name="form">The parsed form values</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment info holder
    /// </returns>
    public Task<ProcessPaymentRequest> GetPaymentInfoAsync(IFormCollection form)
    {
        return Task.FromResult(new ProcessPaymentRequest());
    }

    /// <summary>
    /// Gets a configuration page URL
    /// </summary>
    public override string GetConfigurationPageUrl()
    {
        return _nopUrlHelper.RouteUrl(GoPayDefaults.Route.Configuration);
    }

    /// <summary>
    /// Gets a view component for displaying plugin in public store ("payment info" checkout step)
    /// </summary>
    public Type GetPublicViewComponent()
    {
        return typeof(PaymentInfoViewComponent);
    }

    /// <summary>
    /// Gets widget zones where this widget should be rendered
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the widget zones
    /// </returns>
    public Task<IList<string>> GetWidgetZonesAsync()
    {
        return Task.FromResult<IList<string>>(new List<string>
        {
            PublicWidgetZones.OrderSummaryPaymentMethodInfo,
            PublicWidgetZones.CheckoutPaymentMethodBottom,
            PublicWidgetZones.OpCheckoutPaymentMethodBottom,
            AdminWidgetZones.OrderDetailsBlock
        });
    }

    /// <summary>
    /// Gets a type of a view component for displaying widget
    /// </summary>
    /// <param name="widgetZone">Name of the widget zone</param>
    /// <returns>View component type</returns>
    public Type GetWidgetViewComponent(string widgetZone)
    {
        ArgumentNullException.ThrowIfNull(widgetZone);

        if (widgetZone.Equals(PublicWidgetZones.OrderSummaryPaymentMethodInfo))
            return typeof(FallbackCurrencyNoticeViewComponent);

        if (widgetZone.Equals(PublicWidgetZones.CheckoutPaymentMethodBottom) || widgetZone.Equals(PublicWidgetZones.OpCheckoutPaymentMethodBottom))
            return typeof(PaymentMethodLogosViewComponent);

        if (widgetZone.Equals(AdminWidgetZones.OrderDetailsBlock))
            return typeof(OrderBlockViewComponent);

        return null;
    }

    /// <summary>
    /// Install the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task InstallAsync()
    {
        //settings: the test environment, no credentials, no accepted currency, no fee
        await _settingService.SaveSettingAsync(new GoPaySettings());

        //an active widget, but not activated as a payment method: that is the merchant's step
        await _widgetService.ActivateAsync();

        //texts
        await _localeService.InstallAsync();

        //the friendly name of plugin.json, written back after an update
        if (!string.IsNullOrWhiteSpace(PluginDescriptor?.FriendlyName))
            await _settingService.SetSettingAsync(GoPayDefaults.FriendlyNameSettingKey, PluginDescriptor.FriendlyName);

        //message template of the alert e-mails
        await _alertMessageService.InstallTemplateAsync();

        //schedule task
        if (await _scheduleTaskService.GetTaskByTypeAsync(GoPayDefaults.EventLogTask.Type) is null)
        {
            await _scheduleTaskService.InsertTaskAsync(new()
            {
                Enabled = true,
                StopOnError = false,
                LastEnabledUtc = DateTime.UtcNow,
                Name = GoPayDefaults.EventLogTask.Name,
                Type = GoPayDefaults.EventLogTask.Type,
                Seconds = GoPayDefaults.EventLogTask.Period
            });
        }

        await base.InstallAsync();
    }

    /// <summary>
    /// Uninstall the plugin
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UninstallAsync()
    {
        //the plugin tables are kept, see SchemaMigration

        if (_paymentSettings.ActivePaymentMethodSystemNames.Contains(GoPayDefaults.SystemName))
        {
            _paymentSettings.ActivePaymentMethodSystemNames.Remove(GoPayDefaults.SystemName);
            await _settingService.SaveSettingAsync(_paymentSettings);
        }

        if (_widgetSettings.ActiveWidgetSystemNames.Contains(GoPayDefaults.SystemName))
        {
            _widgetSettings.ActiveWidgetSystemNames.Remove(GoPayDefaults.SystemName);
            await _settingService.SaveSettingAsync(_widgetSettings);
        }

        //settings
        await _settingService.DeleteSettingAsync<GoPaySettings>();
        var friendlyName = await _settingService.GetSettingAsync(GoPayDefaults.FriendlyNameSettingKey);
        if (friendlyName is not null)
            await _settingService.DeleteSettingAsync(friendlyName);

        //texts
        await _localeService.UninstallAsync();

        //message template of the alert e-mails
        await _alertMessageService.UninstallTemplateAsync();

        //schedule task
        var task = await _scheduleTaskService.GetTaskByTypeAsync(GoPayDefaults.EventLogTask.Type);
        if (task is not null)
            await _scheduleTaskService.DeleteTaskAsync(task);

        await base.UninstallAsync();
    }

    /// <summary>
    /// Update plugin
    /// </summary>
    /// <param name="currentVersion">Current version of plugin</param>
    /// <param name="targetVersion">New version of plugin</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public override async Task UpdateAsync(string currentVersion, string targetVersion)
    {
        //texts added by the new version; the existing ones stay as they are, with the merchant's edits
        await _localeService.AddMissingAsync();

        //an existing message template of the alert e-mails stays as the merchant has it
        await _alertMessageService.InstallTemplateAsync();

        //nopCommerce's "Edit" window of the plugin could switch the widget off before version 1.1
        await _widgetService.ActivateAsync();

        //the update replaced plugin.json, and with it the friendly name the merchant gave the plugin
        await RestoreFriendlyNameAsync();

        await base.UpdateAsync(currentVersion, targetVersion);
    }

    /// <summary>
    /// Gets a payment method description that will be displayed on checkout pages in the public store
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task<string> GetPaymentMethodDescriptionAsync()
    {
        return await _checkoutService.GetPaymentMethodDescriptionAsync();
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets a value indicating whether capture is supported
    /// </summary>
    public bool SupportCapture => false;

    /// <summary>
    /// Gets a value indicating whether void is supported
    /// </summary>
    public bool SupportVoid => false;

    /// <summary>
    /// Gets a value indicating whether refund is supported
    /// </summary>
    public bool SupportRefund => true;

    /// <summary>
    /// Gets a value indicating whether partial refund is supported
    /// </summary>
    public bool SupportPartiallyRefund => true;

    /// <summary>
    /// Gets a recurring payment type of payment method
    /// </summary>
    public RecurringPaymentType RecurringPaymentType => RecurringPaymentType.NotSupported;

    /// <summary>
    /// Gets a payment method type
    /// </summary>
    public PaymentMethodType PaymentMethodType => PaymentMethodType.Redirection;

    /// <summary>
    /// Gets a value indicating whether we should display a payment information page for this plugin
    /// </summary>
    public bool SkipPaymentInfo => true;

    /// <summary>
    /// Gets a value indicating whether to hide this plugin on the widget list page in the admin area
    /// </summary>
    public bool HideInWidgetList => true;

    #endregion
}

using System.Reflection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Domain.Localization;
using Nop.Core.Domain.Orders;
using Nop.Core.Events;
using Nop.Data;
using Nop.Services.Configuration;
using Nop.Services.Events;
using Nop.Services.Logging;
using Nop.Services.Plugins;
using Nop.Web.Areas.Admin.Models.Orders;
using Nop.Web.Framework.Events;
using Nop.Web.Framework.Models;
using Nop.Web.Models.Checkout;
using Nop.Web.Models.Order;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the plugin event consumer
/// </summary>
public class EventConsumer :
    IConsumer<EntityDeletedEvent<Order>>,
    IConsumer<EntityInsertedEvent<Language>>,
    IConsumer<ModelPreparedEvent<BaseNopModel>>,
    IConsumer<OrderStatusChangedEvent>,
    IConsumer<PluginUpdatedEvent>
{
    #region Fields

    private readonly IHttpContextAccessor _httpContextAccessor;
    private readonly IServiceProvider _serviceProvider;

    #endregion

    #region Ctor

    public EventConsumer(IHttpContextAccessor httpContextAccessor,
        IServiceProvider serviceProvider)
    {
        //nopCommerce builds this class for every model it prepares and for every change of an order status, in every request.
        //What the plugin needs for the rare case that concerns it is therefore taken from the container only then
        _httpContextAccessor = httpContextAccessor;
        _serviceProvider = serviceProvider;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a value indicating whether the current request is the passed action of an order controller, whatever its method
    /// </summary>
    /// <param name="action">Action name</param>
    /// <returns>True when it is</returns>
    private bool IsOrderAction(string action)
    {
        var routeValues = _httpContextAccessor.HttpContext?.GetRouteData()?.Values;

        return string.Equals(routeValues?["controller"]?.ToString(), "Order", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(routeValues?["action"]?.ToString(), action, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Get a value indicating whether the current request opens an order page: a GET of the passed action of an order controller
    /// </summary>
    /// <param name="action">Action name</param>
    /// <returns>True when it does</returns>
    private bool IsOrderPage(string action)
    {
        var httpContext = _httpContextAccessor.HttpContext;

        return httpContext is not null && HttpMethods.IsGet(httpContext.Request.Method) && IsOrderAction(action);
    }

    /// <summary>
    /// Copy the plain values (texts, numbers, dates, flags) of a model to another one of the same type. Lists stay as they are
    /// </summary>
    /// <typeparam name="TModel">Type of the model</typeparam>
    /// <param name="source">Model to take the values from</param>
    /// <param name="target">Model to write the values to</param>
    private static void CopyValues<TModel>(TModel source, TModel target)
    {
        foreach (var property in typeof(TModel).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length > 0)
                continue;

            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime) || type == typeof(Guid))
                property.SetValue(target, property.GetValue(source));
        }
    }

    /// <summary>
    /// Check the payments of the order whose page is being opened; when that changed the order, get the order as it is now
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the order when the page model has to be corrected; otherwise null
    /// </returns>
    private async Task<Order> CheckOpenedOrderAsync(int orderId)
    {
        var orderRepository = _serviceProvider.GetRequiredService<IRepository<Order>>();
        var order = await orderRepository.Table.FirstOrDefaultAsync(order => order.Id == orderId);
        if (order is null || order.Deleted || !await _serviceProvider.GetRequiredService<GoPayOrderOpenedService>().CheckAsync(order))
            return null;

        return await orderRepository.Table.FirstOrDefaultAsync(order => order.Id == orderId);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Handle the order status changed event: the untouched GoPay payments of an order that became cancelled,
    /// by anyone or by nopCommerce's auto-cancel, are cancelled at GoPay
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        if (eventMessage?.Order is null || eventMessage.Order.OrderStatus != OrderStatus.Cancelled ||
            eventMessage.PreviousOrderStatus == OrderStatus.Cancelled)
        {
            return;
        }

        //an order of another payment method is none of the plugin's business
        if (!string.Equals(eventMessage.Order.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
            return;

        await _serviceProvider.GetRequiredService<GoPayCancellationService>().CancelPaymentsAsync(eventMessage.Order);
    }

    /// <summary>
    /// Handle the entity deleted event of an order: nopCommerce deletes an order without changing its status. The untouched
    /// GoPay payments of a deleted order are cancelled at GoPay as those of a cancelled one
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(EntityDeletedEvent<Order> eventMessage)
    {
        //an order of another payment method is none of the plugin's business
        if (!string.Equals(eventMessage?.Entity?.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
            return;

        await _serviceProvider.GetRequiredService<GoPayCancellationService>().CancelPaymentsAsync(eventMessage.Entity);
    }

    /// <summary>
    /// Handle the entity inserted event of a language: a language added to the shop after the plugin gets the texts of the plugin
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(EntityInsertedEvent<Language> eventMessage)
    {
        await _serviceProvider.GetRequiredService<GoPayLocaleService>().AddMissingAsync();
    }

    /// <summary>
    /// Handle the plugin updated event, raised by the "Edit" window of the plugin and by the list of payment methods.
    /// The friendly name is kept, because nopCommerce stores it only in plugin.json, which an update replaces
    /// (<see cref="GoPayPaymentMethod.UpdateAsync"/> writes it back).
    /// The "Edit" window has one box "Is enabled" for a plugin that is a payment method
    /// and a widget: saving it while the payment option is not active (to rename or to limit it) switches the widget off as well,
    /// and the plugin is not in the list of widgets, where it could be switched on again
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(PluginUpdatedEvent eventMessage)
    {
        if (!string.Equals(eventMessage?.Plugin?.SystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase) || !eventMessage.Plugin.Installed)
            return;

        if (!string.IsNullOrWhiteSpace(eventMessage.Plugin.FriendlyName))
            await _serviceProvider.GetRequiredService<ISettingService>().SetSettingAsync(GoPayDefaults.FriendlyNameSettingKey, eventMessage.Plugin.FriendlyName);

        await _serviceProvider.GetRequiredService<GoPayWidgetService>().ActivateAsync();
    }

    /// <summary>
    /// Handle the model prepared event. In checkout, the logo of the payment option is set to the one the merchant chose.
    /// When the merchant opens an order, the notices about refund requests GoPay accepted are shown (see <see cref="GoPayRefundNoticeService"/>).
    /// When the merchant or the customer opens an order, its GoPay payments are checked
    /// (see <see cref="GoPayOrderOpenedService"/>) and, after a change, the statuses the page shows are corrected.
    /// The page is shown whatever happens here
    /// </summary>
    /// <param name="eventMessage">Event message</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task HandleEventAsync(ModelPreparedEvent<BaseNopModel> eventMessage)
    {
        try
        {
            //a refund request GoPay accepted is told on the order page: after the redirect of "Refund", or when the "Partial refund"
            //window closes and refreshes the page behind it, which nopCommerce does with a GET and a POST of the page at the same time
            if (eventMessage?.Model is OrderModel noticeModel && IsOrderAction("Edit"))
                _serviceProvider.GetRequiredService<GoPayRefundNoticeService>().Show(noticeModel.Id);

            if (eventMessage?.Model is OrderModel adminModel && IsOrderPage("Edit"))
            {
                var order = await CheckOpenedOrderAsync(adminModel.Id);
                if (order is not null)
                {
                    CopyValues(await _serviceProvider.GetRequiredService<Nop.Web.Areas.Admin.Factories.IOrderModelFactory>()
                        .PrepareOrderModelAsync(null, order), adminModel);
                }
            }
            else if (eventMessage?.Model is CheckoutPaymentMethodModel paymentMethodModel)
            {
                //the logo next to the payment option is the merchant's choice; nopCommerce knows only the plugin icon, the file logo.png
                var paymentMethod = paymentMethodModel.PaymentMethods?.FirstOrDefault(method =>
                    string.Equals(method.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase));
                if (paymentMethod is not null)
                    paymentMethod.LogoUrl = await _serviceProvider.GetRequiredService<GoPayCheckoutService>().GetLogoUrlAsync(paymentMethod.LogoUrl);
            }
            else if (eventMessage?.Model is OrderDetailsModel publicModel && IsOrderPage("Details"))
            {
                var order = await CheckOpenedOrderAsync(publicModel.Id);
                if (order is not null)
                    CopyValues(await _serviceProvider.GetRequiredService<Nop.Web.Factories.IOrderModelFactory>().PrepareOrderDetailsModelAsync(order), publicModel);
            }
        }
        catch (Exception exception)
        {
            try
            {
                await _serviceProvider.GetRequiredService<ILogger>()
                    .WarningAsync($"{GoPayDefaults.LogPrefix} A page model could not be completed by the plugin. {exception.Message}", exception);
            }
            catch
            {
                //nothing more can be done
            }
        }
    }

    #endregion
}

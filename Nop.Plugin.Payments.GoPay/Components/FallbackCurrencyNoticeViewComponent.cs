using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Web.Framework.Components;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Models.ShoppingCart;

namespace Nop.Plugin.Payments.GoPay.Components;

/// <summary>
/// Represents the view component that tells the customer, before the order is confirmed, the currency and the amount
/// that will be charged when the fallback currency is used. It is rendered in the payment box of the order summary
/// on the confirm step, in both checkout modes, for every customer; it shows something only when this payment option is selected
/// </summary>
public class FallbackCurrencyNoticeViewComponent : NopViewComponent
{
    #region Fields

    private readonly GoPayCheckoutService _checkoutService;

    #endregion

    #region Ctor

    public FallbackCurrencyNoticeViewComponent(GoPayCheckoutService checkoutService)
    {
        _checkoutService = checkoutService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Invoke view component
    /// </summary>
    /// <param name="widgetZone">Widget zone name</param>
    /// <param name="additionalData">Additional data</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the view component result
    /// </returns>
    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        if (!PublicWidgetZones.OrderSummaryPaymentMethodInfo.Equals(widgetZone))
            return Content(string.Empty);

        //nopCommerce renders the zone inside the order review data, which it displays on the confirm step only
        if (additionalData is ShoppingCartModel.OrderReviewDataModel { Display: false })
            return Content(string.Empty);

        var notice = await _checkoutService.GetFallbackCurrencyNoticeAsync();
        if (string.IsNullOrEmpty(notice))
            return Content(string.Empty);

        return View("~/Plugins/Payments.GoPay/Views/Public/_FallbackCurrencyNotice.cshtml", notice);
    }

    #endregion
}

using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Web.Framework.Components;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Models.Checkout;

namespace Nop.Plugin.Payments.GoPay.Components;

/// <summary>
/// Represents the view component that shows the payment method logos the merchant chose under the payment option, on the payment
/// method step of both checkout modes. nopCommerce renders the list of options without a place for it, so the component is
/// rendered in the widget zone below the list and a script moves the logos into the option. When the option is not found
/// (a theme with other markup), nothing is shown
/// </summary>
public class PaymentMethodLogosViewComponent : NopViewComponent
{
    #region Fields

    private readonly GoPayCheckoutService _checkoutService;

    #endregion

    #region Ctor

    public PaymentMethodLogosViewComponent(GoPayCheckoutService checkoutService)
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
        if (!PublicWidgetZones.CheckoutPaymentMethodBottom.Equals(widgetZone) && !PublicWidgetZones.OpCheckoutPaymentMethodBottom.Equals(widgetZone))
            return Content(string.Empty);

        //nopCommerce passes the model of the list of payment options
        if (additionalData is not CheckoutPaymentMethodModel model || model.PaymentMethods?.Any(method =>
                string.Equals(method.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase)) != true)
        {
            return Content(string.Empty);
        }

        var logos = await _checkoutService.GetPaymentMethodLogosAsync();
        if (!logos.Any())
            return Content(string.Empty);

        return View("~/Plugins/Payments.GoPay/Views/Public/_PaymentMethodLogos.cshtml", logos);
    }

    #endregion
}

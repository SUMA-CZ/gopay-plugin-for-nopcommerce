using Microsoft.AspNetCore.Mvc;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.GoPay.Components;

/// <summary>
/// Represents the view component that tells the customer, before the order is confirmed, the currency and the amount
/// that will be charged when the fallback currency is used. It is rendered in the payment box of the order summary
/// on the confirm step, in both checkout modes, for every customer; it shows something only when this payment option is selected
/// </summary>
public class FallbackCurrencyNoticeViewComponent : NopViewComponent
{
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
    public Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //nothing is shown until package 1.5 implements the notice
        return Task.FromResult<IViewComponentResult>(Content(string.Empty));
    }

    #endregion
}

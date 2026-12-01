using Microsoft.AspNetCore.Mvc;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.GoPay.Components;

/// <summary>
/// Represents the view component of the payment information step of checkout. The customer chooses the payment method
/// on the gateway, so the step is skipped and there is nothing to show
/// </summary>
public class PaymentInfoViewComponent : NopViewComponent
{
    #region Methods

    /// <summary>
    /// Invoke view component
    /// </summary>
    /// <returns>View component result</returns>
    public IViewComponentResult Invoke()
    {
        return Content(string.Empty);
    }

    #endregion
}

using Microsoft.AspNetCore.Mvc;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Web.Areas.Admin.Models.Orders;
using Nop.Web.Framework.Components;

namespace Nop.Plugin.Payments.GoPay.Components.Admin;

/// <summary>
/// Represents the view component that shows the GoPay payments of an order on its admin page
/// </summary>
public class OrderBlockViewComponent : NopViewComponent
{
    #region Fields

    private readonly GoPayAdminModelFactory _modelFactory;

    #endregion

    #region Ctor

    public OrderBlockViewComponent(GoPayAdminModelFactory modelFactory)
    {
        _modelFactory = modelFactory;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Invoke the view component
    /// </summary>
    /// <param name="widgetZone">Widget zone name</param>
    /// <param name="additionalData">Additional data: the model of the admin order page</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the view component result
    /// </returns>
    public async Task<IViewComponentResult> InvokeAsync(string widgetZone, object additionalData)
    {
        //nopCommerce keeps the payment, the totals and the notes of an order from a vendor; this block shows them all
        if (additionalData is not OrderModel { IsLoggedInAsVendor: false } orderModel)
            return Content(string.Empty);

        try
        {
            //nothing for an order that has no GoPay payment
            var model = await _modelFactory.PrepareOrderBlockModelAsync(orderModel.Id);
            if (model is null)
                return Content(string.Empty);

            return View("~/Plugins/Payments.GoPay/Views/Admin/_OrderBlock.cshtml", model);
        }
        catch
        {
            //the order page is shown whatever happens to the block
            return Content(string.Empty);
        }
    }

    #endregion
}

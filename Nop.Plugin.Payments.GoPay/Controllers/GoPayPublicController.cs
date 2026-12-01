using Microsoft.AspNetCore.Mvc;
using Nop.Core.Http;
using Nop.Web.Controllers;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the controller of the pages the customer sees: the return from the gateway, its result pages and paying again
/// </summary>
[AutoValidateAntiforgeryToken]
public class GoPayPublicController : BasePublicController
{
    #region Methods

    /// <summary>
    /// The customer's browser comes back from the gateway. The return proves nothing; it leads to the status check
    /// and then to the page for the state GoPay reports
    /// </summary>
    /// <param name="id">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    public Task<IActionResult> Return(string id)
    {
        //a payment the shop does not know leads to the home page; until package 1.8 that is every payment
        return Task.FromResult<IActionResult>(RedirectToRoute(NopRouteNames.General.HOMEPAGE));
    }

    /// <summary>
    /// The "payment failed" page of an order whose payment could not be created
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    public Task<IActionResult> PaymentFailed(int orderId)
    {
        return Task.FromResult<IActionResult>(RedirectToRoute(NopRouteNames.General.HOMEPAGE));
    }

    /// <summary>
    /// The customer wants to pay an unpaid order again
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    [HttpPost]
    public Task<IActionResult> PayAgain(int orderId)
    {
        return Task.FromResult<IActionResult>(RedirectToRoute(NopRouteNames.General.HOMEPAGE));
    }

    #endregion
}

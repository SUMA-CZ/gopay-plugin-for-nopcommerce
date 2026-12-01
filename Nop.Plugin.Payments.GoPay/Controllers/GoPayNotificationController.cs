using Microsoft.AspNetCore.Mvc;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the controller GoPay's server calls. It is not derived from the base controllers of the shop:
/// their filters would create a guest customer for every call
/// </summary>
public class GoPayNotificationController : Controller
{
    #region Methods

    /// <summary>
    /// GoPay tells that a payment changed its state. The call carries the payment identifier and nothing else and proves nothing;
    /// it leads to the status check. GoPay is answered 200 when the check is done or the shop does not know the payment,
    /// 503 when GoPay could not be asked
    /// </summary>
    /// <param name="id">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    [HttpGet]
    public Task<IActionResult> Notification(string id)
    {
        //the shop knows no payment until package 1.9 implements the endpoint
        return Task.FromResult<IActionResult>(Ok());
    }

    #endregion
}

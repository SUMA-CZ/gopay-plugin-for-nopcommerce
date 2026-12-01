using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that creates GoPay payments for orders
/// </summary>
public class GoPayPaymentService
{
    #region Fields

    private readonly GoPayHttpClient _goPayHttpClient;

    #endregion

    #region Ctor

    public GoPayPaymentService(GoPayHttpClient goPayHttpClient)
    {
        _goPayHttpClient = goPayHttpClient;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Start the payment of an order and say where to send the customer.
    /// The customer continues with the payment returned by <see cref="GoPayPayAgainService.FindReusablePaymentAsync"/> when there is one.
    /// Otherwise a payment is created at GoPay for the amount and currency given by <see cref="GoPayCurrencyService.GetOrderChargeAsync"/>,
    /// with the settings of the order's store; its record is stored and a note is written to the order.
    /// When the payment cannot be created the order stays unpaid, a note is written, the merchant is alerted
    /// and the result leads to the "payment failed" page. This method never throws
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result with the address to send the customer to
    /// </returns>
    public virtual Task<GoPayStartResult> StartAsync(Order order)
    {
        throw new NotImplementedException();
    }

    #endregion
}

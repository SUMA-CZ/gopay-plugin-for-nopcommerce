using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the rules for paying an order again
/// </summary>
public class GoPayPayAgainService
{
    #region Fields

    private readonly GoPayPaymentRecordService _paymentRecordService;

    #endregion

    #region Ctor

    public GoPayPayAgainService(GoPayPaymentRecordService paymentRecordService)
    {
        _paymentRecordService = paymentRecordService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get a value indicating whether an order can be paid (again) through the plugin: it is an order of this payment method,
    /// it is not paid, not cancelled and not deleted, and none of its payments is waiting for its result
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the order can be paid
    /// </returns>
    public virtual Task<bool> CanPayAsync(Order order)
    {
        //paying again is not offered until package 1.8 implements the rules
        return Task.FromResult(false);
    }

    /// <summary>
    /// Find the payment of an order the customer can continue with instead of getting a new one: nobody tried to pay it,
    /// it has not expired, its currency is still the one to charge and its amount still equals the order total
    /// multiplied by the rate stored on its record
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the record of the payment to continue with; null when a new payment is to be created
    /// </returns>
    public virtual Task<GoPayPayment> FindReusablePaymentAsync(Order order)
    {
        //a new payment is created every time until package 1.8 implements the rule
        return Task.FromResult<GoPayPayment>(null);
    }

    #endregion
}

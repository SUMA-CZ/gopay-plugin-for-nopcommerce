using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Models.Public;

namespace Nop.Plugin.Payments.GoPay.Factories;

/// <summary>
/// Represents the factory of the models of the pages shown to the customer
/// </summary>
public class GoPayPublicModelFactory
{
    #region Methods

    /// <summary>
    /// Prepare the model of a page shown to the customer after the payment
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model
    /// </returns>
    public virtual Task<PaymentResultModel> PreparePaymentResultModelAsync(Order order)
    {
        throw new NotImplementedException();
    }

    #endregion
}

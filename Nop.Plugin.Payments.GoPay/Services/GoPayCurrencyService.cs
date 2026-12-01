using Nop.Core.Domain.Orders;
using Nop.Services.Directory;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that decides which currency and which amount is charged
/// </summary>
public class GoPayCurrencyService
{
    #region Fields

    private readonly ICurrencyService _currencyService;

    #endregion

    #region Ctor

    public GoPayCurrencyService(ICurrencyService currencyService)
    {
        _currencyService = currencyService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the code of the currency a customer shopping in the passed currency is charged in:
    /// the customer's currency when it is accepted; the fallback currency when the settings say so
    /// </summary>
    /// <param name="settings">Settings of the store</param>
    /// <param name="customerCurrencyCode">Code of the currency the customer shops in</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the currency code; null when there is no currency to charge and the payment option is not offered
    /// </returns>
    public virtual Task<string> GetChargeCurrencyCodeAsync(GoPaySettings settings, string customerCurrencyCode)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get what is charged for an order, computed from the order as stored in the shop.
    /// Customer's currency accepted: the order total multiplied by the order's own currency rate.
    /// Fallback currency: the order total converted with the exchange rate of the shop at this moment
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="settings">Settings of the order's store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the charge; null when there is no currency to charge
    /// </returns>
    public virtual Task<GoPayCharge> GetOrderChargeAsync(Order order, GoPaySettings settings)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Convert an amount to minor units of a currency, as GoPay expects it
    /// </summary>
    /// <param name="amount">Amount</param>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Amount in minor units</returns>
    public virtual long ToMinorUnits(decimal amount, string currencyCode)
    {
        throw new NotImplementedException();
    }

    #endregion
}

using System.Globalization;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Catalog;
using Nop.Services.Directory;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that decides which currency and which amount is charged
/// </summary>
public class GoPayCurrencyService
{
    #region Fields

    private readonly CurrencySettings _currencySettings;
    private readonly ICurrencyService _currencyService;
    private readonly IOrderTotalCalculationService _orderTotalCalculationService;
    private readonly IPriceCalculationService _priceCalculationService;

    /// <summary>
    /// The number of minor units in one unit of each currency GoPay can charge
    /// </summary>
    private const int MINOR_UNITS = 100;

    #endregion

    #region Ctor

    public GoPayCurrencyService(CurrencySettings currencySettings,
        ICurrencyService currencyService,
        IOrderTotalCalculationService orderTotalCalculationService,
        IPriceCalculationService priceCalculationService)
    {
        _currencySettings = currencySettings;
        _currencyService = currencyService;
        _orderTotalCalculationService = orderTotalCalculationService;
        _priceCalculationService = priceCalculationService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get the code of a currency the way GoPay writes it
    /// </summary>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Currency code; null when GoPay cannot charge the currency</returns>
    private static string GetSupportedCurrencyCode(string currencyCode)
    {
        return GoPayDefaults.SupportedCurrencies
            .FirstOrDefault(supportedCode => supportedCode.Equals(currencyCode?.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Get the code of a currency when the merchant accepts it
    /// </summary>
    /// <param name="settings">Settings of the store</param>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Currency code the way GoPay writes it; null when the currency is not accepted</returns>
    private static string GetAcceptedCurrencyCode(GoPaySettings settings, string currencyCode)
    {
        var supportedCode = GetSupportedCurrencyCode(currencyCode);
        if (supportedCode is null || settings.AcceptedCurrencyCodes is null)
            return null;

        return settings.AcceptedCurrencyCodes.Any(acceptedCode => supportedCode.Equals(acceptedCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            ? supportedCode
            : null;
    }

    /// <summary>
    /// Get the rate of the fallback currency at this moment: units of the fallback currency per unit of the primary store currency
    /// </summary>
    /// <param name="settings">Settings of the store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the currency code and the rate; null when the fallback currency is not to be used,
    /// is not accepted, does not exist in the shop or has no exchange rate
    /// </returns>
    private async Task<(string CurrencyCode, decimal Rate)?> GetFallbackRateAsync(GoPaySettings settings)
    {
        if (settings.UnacceptedCurrencyBehavior != UnacceptedCurrencyBehavior.ChargeFallbackCurrency)
            return null;

        var currencyCode = GetAcceptedCurrencyCode(settings, settings.FallbackCurrencyCode);
        if (currencyCode is null)
            return null;

        //the currency does not have to be published
        var currency = await _currencyService.GetCurrencyByCodeAsync(currencyCode);
        if (currency is null)
            return null;

        decimal rate;
        try
        {
            rate = await _currencyService.ConvertFromPrimaryStoreCurrencyAsync(decimal.One, currency);
        }
        catch
        {
            //nopCommerce throws when a currency needed for the conversion has no exchange rate
            return null;
        }

        rate = Math.Round(rate, GoPayDefaults.RateDecimals);

        return rate > decimal.Zero ? (currencyCode, rate) : null;
    }

    /// <summary>
    /// Get what is charged for a total
    /// </summary>
    /// <param name="total">Total in the primary store currency</param>
    /// <param name="customerCurrencyCode">Code of the currency the customer shops in</param>
    /// <param name="customerCurrencyRate">Rate of the customer's currency: its units per unit of the primary store currency</param>
    /// <param name="settings">Settings of the store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the charge; null when there is no currency to charge
    /// </returns>
    private async Task<GoPayCharge> GetChargeAsync(decimal total, string customerCurrencyCode, decimal customerCurrencyRate, GoPaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var currencyCode = GetAcceptedCurrencyCode(settings, customerCurrencyCode);
        var rate = customerCurrencyRate;
        var isFallbackCurrency = currencyCode is null;
        if (isFallbackCurrency)
        {
            var fallback = await GetFallbackRateAsync(settings);
            if (fallback is null)
                return null;

            (currencyCode, rate) = fallback.Value;
        }

        //the rate has as many decimals as are kept with the payment, so that the amount can be computed from the stored rate again
        rate = Math.Round(rate, GoPayDefaults.RateDecimals);

        var (amount, amountInMinorUnits) = await GetAmountAsync(total, rate, currencyCode);

        return new GoPayCharge
        {
            CurrencyCode = currencyCode,
            Amount = amount,
            AmountInMinorUnits = amountInMinorUnits,
            Rate = rate,
            IsFallbackCurrency = isFallbackCurrency
        };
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
    public virtual async Task<string> GetChargeCurrencyCodeAsync(GoPaySettings settings, string customerCurrencyCode)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return GetAcceptedCurrencyCode(settings, customerCurrencyCode)
            ?? (await GetFallbackRateAsync(settings))?.CurrencyCode;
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
    public virtual async Task<GoPayCharge> GetOrderChargeAsync(Order order, GoPaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(order);

        return await GetChargeAsync(order.OrderTotal, order.CustomerCurrencyCode, order.CurrencyRate, settings);
    }

    /// <summary>
    /// Get what would be charged for a shopping cart, if it were ordered now: the same calculation as for an order,
    /// with the total of the cart and the rate an order placed now would get
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <param name="customerCurrency">Currency the customer shops in</param>
    /// <param name="settings">Settings of the current store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the charge; null when there is no currency to charge or the total of the cart is not known yet
    /// </returns>
    public virtual async Task<GoPayCharge> GetCartChargeAsync(IList<ShoppingCartItem> cart, Currency customerCurrency, GoPaySettings settings)
    {
        return await GetCartChargeAsync(cart, customerCurrency, settings, true);
    }

    /// <summary>
    /// Get what would be charged for a shopping cart, if it were ordered now, with or without the additional fee of the
    /// payment method the customer has selected. nopCommerce adds the fee of the selected method only: before this payment
    /// option is selected the total holds the fee of another method, or none
    /// </summary>
    /// <param name="cart">Shopping cart</param>
    /// <param name="customerCurrency">Currency the customer shops in</param>
    /// <param name="settings">Settings of the current store</param>
    /// <param name="usePaymentMethodAdditionalFee">Whether the total includes the additional fee of the selected payment method</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the charge; null when there is no currency to charge or the total of the cart is not known yet
    /// </returns>
    public virtual async Task<GoPayCharge> GetCartChargeAsync(IList<ShoppingCartItem> cart, Currency customerCurrency, GoPaySettings settings,
        bool usePaymentMethodAdditionalFee)
    {
        ArgumentNullException.ThrowIfNull(cart);
        ArgumentNullException.ThrowIfNull(customerCurrency);

        var total = (await _orderTotalCalculationService
            .GetShoppingCartTotalAsync(cart, usePaymentMethodAdditionalFee: usePaymentMethodAdditionalFee)).shoppingCartTotal;
        if (!total.HasValue)
            return null;

        //the rate nopCommerce stores on an order (see OrderProcessingService.PrepareAndValidateCustomerAsync)
        var primaryStoreCurrency = await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId);
        if (primaryStoreCurrency is null || primaryStoreCurrency.Rate == decimal.Zero)
            return null;

        return await GetChargeAsync(total.Value, customerCurrency.CurrencyCode, customerCurrency.Rate / primaryStoreCurrency.Rate, settings);
    }

    /// <summary>
    /// Get the amount charged for a total at a rate. It is the one calculation of a charged amount: the amount of a new payment
    /// and the check whether an earlier payment still matches its order both come from here.
    /// The same calculation and the same rounding as nopCommerce uses to show the total of a placed order
    /// (see OrderModelFactory.PrepareOrderDetailsModelAsync and PriceFormatter.FormatPriceAsync)
    /// </summary>
    /// <param name="total">Total in the primary store currency</param>
    /// <param name="rate">Rate: units of the charged currency per unit of the total</param>
    /// <param name="currencyCode">Code of the charged currency</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the amount in the charged currency and the same amount in its minor units
    /// </returns>
    public virtual async Task<(decimal Amount, long AmountInMinorUnits)> GetAmountAsync(decimal total, decimal rate, string currencyCode)
    {
        var currency = await _currencyService.GetCurrencyByCodeAsync(currencyCode) ?? new Currency { CurrencyCode = currencyCode };
        var amount = await _priceCalculationService.RoundPriceAsync(_currencyService.ConvertCurrency(total, rate), currency);

        return (amount, ToMinorUnits(amount, currencyCode));
    }

    /// <summary>
    /// Get a value indicating whether a payment is for the total its order has now. It is not when the merchant edited the order
    /// after the payment was created
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the amounts are the same
    /// </returns>
    public virtual async Task<bool> IsForOrderTotalAsync(GoPayPayment payment, Order order)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(order);

        return payment.Rate > decimal.Zero &&
            (await GetAmountAsync(order.OrderTotal, payment.Rate, payment.CurrencyCode)).AmountInMinorUnits == payment.AmountInMinorUnits;
    }

    /// <summary>
    /// Get the code of the primary store currency, the currency of an order total
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the currency code; empty when the shop has no primary store currency
    /// </returns>
    public virtual async Task<string> GetPrimaryStoreCurrencyCodeAsync()
    {
        return (await _currencyService.GetCurrencyByIdAsync(_currencySettings.PrimaryStoreCurrencyId))?.CurrencyCode ?? string.Empty;
    }

    /// <summary>
    /// Get the amount to refund at GoPay for an amount in the currency of the order total, with the rate stored with the payment.
    /// Unlike a charge it is not rounded to the price steps of the currency (cash rounding): what is entered is what is refunded
    /// </summary>
    /// <param name="amount">Amount in the primary store currency</param>
    /// <param name="rate">Rate: units of the charged currency per unit of the order total</param>
    /// <param name="currencyCode">Code of the charged currency</param>
    /// <returns>Amount in minor units of the charged currency</returns>
    public virtual long GetRefundAmountInMinorUnits(decimal amount, decimal rate, string currencyCode)
    {
        return ToMinorUnits(_currencyService.ConvertCurrency(amount, rate), currencyCode);
    }

    /// <summary>
    /// Get the amount in the currency of the order total that an amount refunded at GoPay stands for:
    /// the way back of <see cref="GetRefundAmountInMinorUnits"/>
    /// </summary>
    /// <param name="amountInMinorUnits">Amount in minor units of the charged currency</param>
    /// <param name="rate">Rate: units of the charged currency per unit of the order total</param>
    /// <returns>Amount in the primary store currency</returns>
    public virtual decimal GetOrderAmount(long amountInMinorUnits, decimal rate)
    {
        var amount = FromMinorUnits(amountInMinorUnits);

        return Math.Round(rate > decimal.Zero ? amount / rate : amount, 2);
    }

    /// <summary>
    /// Write an amount with its currency the way it is put into notes and messages for the merchant
    /// </summary>
    /// <param name="amount">Amount</param>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Text</returns>
    public static string Format(decimal amount, string currencyCode)
    {
        return $"{amount.ToString("0.00##", CultureInfo.InvariantCulture)} {currencyCode}".TrimEnd();
    }

    /// <summary>
    /// Convert an amount in minor units, as GoPay sends it, to units of its currency
    /// </summary>
    /// <param name="amountInMinorUnits">Amount in minor units</param>
    /// <returns>Amount</returns>
    public virtual decimal FromMinorUnits(long amountInMinorUnits)
    {
        return (decimal)amountInMinorUnits / MINOR_UNITS;
    }

    /// <summary>
    /// Convert an amount to minor units of a currency, as GoPay expects it
    /// </summary>
    /// <param name="amount">Amount</param>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Amount in minor units</returns>
    public virtual long ToMinorUnits(decimal amount, string currencyCode)
    {
        if (GetSupportedCurrencyCode(currencyCode) is null)
            throw new ArgumentException($"GoPay cannot charge the currency '{currencyCode}'", nameof(currencyCode));

        //each of the currencies GoPay can charge has 100 minor units; the amount is rounded the way nopCommerce rounds a price
        return decimal.ToInt64(Math.Round(amount, 2) * MINOR_UNITS);
    }

    #endregion
}

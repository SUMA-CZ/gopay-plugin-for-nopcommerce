using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Catalog;
using Nop.Services.Directory;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the rules for paying an order again. Everything here works with what the shop has stored; GoPay is not called
/// </summary>
public class GoPayPayAgainService
{
    #region Fields

    private readonly GoPayCurrencyService _goPayCurrencyService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly ICurrencyService _currencyService;
    private readonly IPriceCalculationService _priceCalculationService;

    /// <summary>
    /// The time after which GoPay expires a payment nobody tried to pay (GoPay's default)
    /// </summary>
    private static readonly TimeSpan _paymentLifetime = TimeSpan.FromHours(1);

    /// <summary>
    /// The time before its expiration from which a payment is no longer continued: the customer needs time to pay
    /// </summary>
    private static readonly TimeSpan _paymentReuseMargin = TimeSpan.FromMinutes(5);

    #endregion

    #region Ctor

    public GoPayPayAgainService(GoPayCurrencyService goPayCurrencyService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        ICurrencyService currencyService,
        IPriceCalculationService priceCalculationService)
    {
        _goPayCurrencyService = goPayCurrencyService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _currencyService = currencyService;
        _priceCalculationService = priceCalculationService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a value indicating whether a payment was created for the GoPay account the store of its order uses now
    /// </summary>
    /// <param name="payment">Record of the payment</param>
    /// <param name="settings">Settings of the order's store</param>
    /// <returns>True when the environment and the GoID of the payment are the active ones</returns>
    private bool IsOfActiveAccount(GoPayPayment payment, GoPaySettings settings)
    {
        var credentials = _settingsProvider.GetActiveCredentials(settings);

        return credentials is not null &&
            credentials.IsProduction == payment.IsProduction &&
            credentials.GoId.Equals(payment.GoId?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Get the amount an order costs at the rate a payment was created with, the way the amount of a new payment is computed
    /// (see <see cref="GoPayCurrencyService.GetOrderChargeAsync"/>)
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="payment">Record of the payment</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the amount in minor units of the currency of the payment
    /// </returns>
    private async Task<long> GetAmountAtPaymentRateAsync(Order order, GoPayPayment payment)
    {
        var currency = await _currencyService.GetCurrencyByCodeAsync(payment.CurrencyCode) ?? new Currency { CurrencyCode = payment.CurrencyCode };
        var amount = await _priceCalculationService.RoundPriceAsync(_currencyService.ConvertCurrency(order.OrderTotal, payment.Rate), currency);

        return _goPayCurrencyService.ToMinorUnits(amount, payment.CurrencyCode);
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
    public virtual async Task<bool> CanPayAsync(Order order)
    {
        if (order is null || order.Deleted)
            return false;

        //the plugin never touches an order of another payment method
        if (!GoPayDefaults.SystemName.Equals(order.PaymentMethodSystemName, StringComparison.OrdinalIgnoreCase))
            return false;

        if (order.OrderStatus == OrderStatus.Cancelled)
            return false;

        //paid, refunded or voided: there is nothing to pay
        if (order.PaymentStatus != PaymentStatus.Pending)
            return false;

        //a second payment next to one whose result is not known yet could charge the customer twice
        return !await HasPaymentUnderWayAsync(order);
    }

    /// <summary>
    /// Get a value indicating whether a payment of an order is waiting for its result:
    /// the customer chose a way to pay and GoPay has not said yet how it ended
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when a payment of the order is under way
    /// </returns>
    public virtual async Task<bool> HasPaymentUnderWayAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return (await _paymentRecordService.GetByOrderIdAsync(order.Id))
            .Any(payment => GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN.Equals(payment.State, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Find the payment of an order the customer can continue with instead of getting a new one: it is the newest payment
    /// of the order, nobody tried to pay it, it has not expired, it belongs to the GoPay account the store uses now,
    /// its currency is still the one to charge and its amount still equals the order total multiplied by the rate
    /// stored on its record
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the record of the payment to continue with; null when a new payment is to be created
    /// </returns>
    public virtual async Task<GoPayPayment> FindReusablePaymentAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        var payment = (await _paymentRecordService.GetByOrderIdAsync(order.Id)).FirstOrDefault();
        if (payment is null || string.IsNullOrEmpty(payment.GatewayUrl))
            return null;

        //untouched
        if (!GoPayDefaults.PaymentState.CREATED.Equals(payment.State, StringComparison.OrdinalIgnoreCase))
            return null;

        //not expired, with time left to pay
        if (payment.CreatedOnUtc.Add(_paymentLifetime - _paymentReuseMargin) <= DateTime.UtcNow)
            return null;

        //a payment of the other environment or of another GoID is not continued after the merchant switched
        var settings = await _settingsProvider.GetSettingsAsync(order.StoreId);
        if (!IsOfActiveAccount(payment, settings))
            return null;

        //still the currency to charge
        var currencyCode = await _goPayCurrencyService.GetChargeCurrencyCodeAsync(settings, order.CustomerCurrencyCode);
        if (currencyCode is null || !currencyCode.Equals(payment.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            return null;

        //still the amount of the order; the rate is the one of the payment, today's rate is not looked at
        if (payment.Rate <= decimal.Zero || await GetAmountAtPaymentRateAsync(order, payment) != payment.AmountInMinorUnits)
            return null;

        return payment;
    }

    #endregion
}

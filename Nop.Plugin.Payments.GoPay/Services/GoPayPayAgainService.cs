using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Services.Customers;
using Nop.Services.Payments;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the rules for paying an order again. Everything here works with what the shop has stored; GoPay is not called
/// </summary>
public class GoPayPayAgainService
{
    #region Fields

    private readonly GoPayCurrencyService _currencyService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly ICustomerService _customerService;
    private readonly IPaymentPluginManager _paymentPluginManager;

    #endregion

    #region Ctor

    public GoPayPayAgainService(GoPayCurrencyService currencyService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        ICustomerService customerService,
        IPaymentPluginManager paymentPluginManager)
    {
        _currencyService = currencyService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _customerService = customerService;
        _paymentPluginManager = paymentPluginManager;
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

    #endregion

    #region Methods

    /// <summary>
    /// Get a value indicating whether an order can be paid (again) through the plugin: it is an order of this payment method,
    /// it is not paid, not cancelled and not deleted, the plugin is not kept from its customer and its store,
    /// none of its payments is waiting for its result and none was paid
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

        //the limits to customer roles and to stores, the way nopCommerce checks them before it offers "Retry payment"
        var customer = await _customerService.GetCustomerByIdAsync(order.CustomerId);
        if (await _paymentPluginManager.LoadPluginBySystemNameAsync(GoPayDefaults.SystemName, customer, order.StoreId) is null)
            return false;

        //a second payment next to one whose result is not known yet, or next to one that was paid and has not reached
        //the order yet, could charge the customer twice
        return !await HasPaymentUnderWayAsync(order) && !await HasPaidPaymentAsync(order);
    }

    /// <summary>
    /// Get a value indicating whether GoPay reported a payment of an order as paid. While such an order is still unpaid in the shop,
    /// the order is being marked as paid by another request, or marking it failed and the next signal repeats it;
    /// the customer must not pay once more meanwhile
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when a payment of the order was paid (refunded in part or not)
    /// </returns>
    public virtual async Task<bool> HasPaidPaymentAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return (await _paymentRecordService.GetByOrderIdAsync(order.Id)).Any(payment =>
            GoPayDefaults.PaymentState.PAID.Equals(payment.State, StringComparison.OrdinalIgnoreCase) ||
            GoPayDefaults.PaymentState.PARTIALLY_REFUNDED.Equals(payment.State, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Get a value indicating whether a payment of an order is waiting for its result:
    /// the customer chose a way to pay and GoPay has not said yet how it ended. A payment older than
    /// <see cref="GoPayDefaults.PaymentUnderWayLimit"/> has ended whatever the shop has stored: its state could not be read any more
    /// (its credentials were removed, GoPay does not know it), and it must not stand in the way of its order for ever
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when a payment of the order is under way
    /// </returns>
    public virtual async Task<bool> HasPaymentUnderWayAsync(Order order)
    {
        ArgumentNullException.ThrowIfNull(order);

        var createdAfterUtc = DateTime.UtcNow - GoPayDefaults.PaymentUnderWayLimit;

        return (await _paymentRecordService.GetByOrderIdAsync(order.Id))
            .Any(payment => GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN.Equals(payment.State, StringComparison.OrdinalIgnoreCase) &&
                payment.CreatedOnUtc > createdAfterUtc);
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
        if (payment.CreatedOnUtc.Add(GoPayDefaults.PaymentLifetime - GoPayDefaults.PaymentReuseMargin) <= DateTime.UtcNow)
            return null;

        //a payment of the other environment or of another GoID is not continued after the merchant switched
        var settings = await _settingsProvider.GetSettingsAsync(order.StoreId);
        if (!IsOfActiveAccount(payment, settings))
            return null;

        //still the currency to charge
        var currencyCode = await _currencyService.GetChargeCurrencyCodeAsync(settings, order.CustomerCurrencyCode);
        if (currencyCode is null || !currencyCode.Equals(payment.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase))
            return null;

        //still the amount of the order, computed the way the amount of a new payment is;
        //the rate is the one of the payment, today's rate is not looked at
        return await _currencyService.IsForOrderTotalAsync(payment, order) ? payment : null;
    }

    #endregion
}

using Nop.Core.Domain.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service of the status check made when the customer or the merchant opens an order
/// </summary>
public class GoPayOrderOpenedService
{
    #region Fields

    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayRefundRecordService _refundRecordService;
    private readonly GoPaySynchronizer _synchronizer;

    #endregion

    #region Ctor

    public GoPayOrderOpenedService(GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPaySynchronizer synchronizer)
    {
        _paymentRecordService = paymentRecordService;
        _refundRecordService = refundRecordService;
        _synchronizer = synchronizer;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Check the payments of an opened order with GoPay, when there is something to wait for: a payment that can still
    /// be paid (nobody tried yet, or its result is not known) or a refund GoPay has not settled.
    /// A payment is checked at most once in <see cref="GoPayDefaults.OrderOpenedCheckInterval"/>, however often the order is opened
    /// and whether GoPay answered or not; a payment in any other state is never asked about.
    /// An order of another payment method is not touched
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when a check changed something
    /// </returns>
    public virtual async Task<bool> CheckAsync(Order order)
    {
        if (order is null || !string.Equals(order.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
            return false;

        var payments = await _paymentRecordService.GetByOrderIdAsync(order.Id);
        if (!payments.Any())
            return false;

        var refundedPaymentIds = (await _refundRecordService.GetByOrderIdAsync(order.Id))
            .Where(refund => refund.State == GoPayDefaults.RefundState.REQUESTED)
            .Select(refund => refund.PaymentRecordId)
            .ToHashSet();

        var changed = false;
        var utcNow = DateTime.UtcNow;
        foreach (var payment in payments)
        {
            var open = payment.State is GoPayDefaults.PaymentState.CREATED or GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN ||
                refundedPaymentIds.Contains(payment.Id);
            if (!open || payment.LastCheckedOnUtc > utcNow - CheckInterval)
                continue;

            //the time is stored before GoPay is asked: while GoPay does not answer, the page must not wait for it with every opening
            payment.LastCheckedOnUtc = utcNow;
            await _paymentRecordService.UpdateAsync(payment);

            changed |= (await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.ORDER_OPENED)).Changed;
        }

        return changed;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the shortest time between two checks of one payment
    /// </summary>
    protected virtual TimeSpan CheckInterval => GoPayDefaults.OrderOpenedCheckInterval;

    #endregion
}

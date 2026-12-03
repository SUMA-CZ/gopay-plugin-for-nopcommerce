using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service of the status check made when the customer or the merchant opens an order
/// </summary>
public class GoPayOrderOpenedService
{
    #region Fields

    private readonly GoPayClaimService _claimService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayRefundRecordService _refundRecordService;
    private readonly GoPaySynchronizer _synchronizer;

    #endregion

    #region Ctor

    public GoPayOrderOpenedService(GoPayClaimService claimService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPaySynchronizer synchronizer)
    {
        _claimService = claimService;
        _paymentRecordService = paymentRecordService;
        _refundRecordService = refundRecordService;
        _synchronizer = synchronizer;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a value indicating whether GoPay reported a payment as paid and its order shows nothing of it: the request that learnt it
    /// died, or failed, before it brought the order in step. A payment that was dealt with (its note is written) is none
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="payment">Payment record</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the order is to be brought in step
    /// </returns>
    private async Task<bool> IsPaidWithoutEffectAsync(Order order, GoPayPayment payment)
    {
        if (order.PaymentStatus is not (PaymentStatus.Pending or PaymentStatus.Authorized) ||
            payment.State is not (GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.PARTIALLY_REFUNDED or GoPayDefaults.PaymentState.REFUNDED))
        {
            return false;
        }

        var noteClaim = await _claimService.GetAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, GoPayDefaults.PaymentState.PAID));

        return noteClaim?.CompletedOnUtc is null;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Check the payments of an opened order with GoPay, when there is something to wait for: a payment that can still
    /// be paid (nobody tried yet, or its result is not known), a paid payment that has not reached its order yet,
    /// or a refund GoPay has not settled.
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
            .Where(GoPayRefundRecordService.IsWaiting)
            .Select(refund => refund.PaymentRecordId)
            .ToHashSet();

        var changed = false;
        var utcNow = DateTime.UtcNow;
        foreach (var payment in payments)
        {
            if (payment.LastCheckedOnUtc > utcNow - CheckInterval)
                continue;

            var open = payment.State is GoPayDefaults.PaymentState.CREATED or GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN ||
                refundedPaymentIds.Contains(payment.Id) ||
                await IsPaidWithoutEffectAsync(order, payment);
            if (!open)
                continue;

            //the time is stored before GoPay is asked: while GoPay does not answer, the page must not wait for it with every opening.
            //The record is read again first: the check of the payment before took its time, and nopCommerce writes the whole row
            var current = await _paymentRecordService.GetByIdAsync(payment.Id) ?? payment;
            current.LastCheckedOnUtc = utcNow;
            await _paymentRecordService.UpdateAsync(current);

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

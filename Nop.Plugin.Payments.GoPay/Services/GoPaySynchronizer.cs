using System.Globalization;
using Microsoft.AspNetCore.Http;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Services.Logging;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the status check: the only code that changes an order because of GoPay.
/// The return, the notification, the event log, the webhook, the opened order and the admin button all lead here
/// </summary>
public class GoPaySynchronizer
{
    #region Constants

    /// <summary>
    /// What stands in place of the state in the claim of the note about a payment that does not match its order
    /// </summary>
    private const string MISMATCH_NOTE = "payment-mismatch";

    #endregion

    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayClaimService _claimService;
    private readonly GoPayCurrencyService _currencyService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayNoteService _noteService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayRefundRecordService _refundRecordService;
    private readonly GoPayRefundService _refundService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly ILogger _logger;
    private readonly IOrderProcessingService _orderProcessingService;
    private readonly IRepository<Order> _orderRepository;

    #endregion

    #region Ctor

    public GoPaySynchronizer(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayClaimService claimService,
        GoPayCurrencyService currencyService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayNoteService noteService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPayRefundService refundService,
        GoPaySettingsProvider settingsProvider,
        ILogger logger,
        IOrderProcessingService orderProcessingService,
        IRepository<Order> orderRepository)
    {
        _accountStateService = accountStateService;
        _alertService = alertService;
        _claimService = claimService;
        _currencyService = currencyService;
        _goPayHttpClient = goPayHttpClient;
        _localeService = localeService;
        _noteService = noteService;
        _paymentRecordService = paymentRecordService;
        _refundRecordService = refundRecordService;
        _refundService = refundService;
        _settingsProvider = settingsProvider;
        _logger = logger;
        _orderProcessingService = orderProcessingService;
        _orderRepository = orderRepository;
    }

    #endregion

    #region Utilities

    #region Texts and log

    /// <summary>
    /// Get a text for the merchant in the default language of the store of the payment
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="resourceName">Resource name</param>
    /// <param name="arguments">Values for the placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    private async Task<string> GetTextAsync(GoPayPayment payment, string resourceName, params object[] arguments)
    {
        return await _localeService.GetMerchantTextAsync(resourceName, payment.StoreId, arguments);
    }

    /// <summary>
    /// Get GoPay's own values about the state of a payment, to be put after the plain sentence:
    /// the state as GoPay sent it and, when GoPay gave them, the payment method used and the reason of a failure
    /// </summary>
    /// <param name="payment">Payment record with the state stored</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the values
    /// </returns>
    private async Task<string> GetGoPayValuesAsync(GoPayPayment payment)
    {
        var values = new List<string> { await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.State", payment.State) };
        if (!string.IsNullOrWhiteSpace(payment.PaymentInstrument))
            values.Add(await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.Method", payment.PaymentInstrument));
        if (!string.IsNullOrWhiteSpace(payment.FailReason))
            values.Add(await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.FailReason", payment.FailReason));

        return string.Join(", ", values);
    }

    /// <summary>
    /// Write an entry to the system log. A log that cannot be written must not change how the check ends
    /// </summary>
    /// <param name="level">Log level</param>
    /// <param name="message">Sentence for the merchant</param>
    /// <param name="payment">Payment record</param>
    /// <param name="source">Where the signal came from</param>
    /// <param name="exception">Exception, when there is one</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogAsync(LogLevel level, string message, GoPayPayment payment, string source, Exception exception = null)
    {
        try
        {
            var text = $"{GoPayDefaults.LogPrefix} {message} Order: {payment?.OrderId}. GoPay payment: {payment?.GoPayPaymentId}. Signal: {source}.";
            switch (level)
            {
                case LogLevel.Error:
                    await _logger.ErrorAsync(text, exception);
                    break;
                case LogLevel.Warning:
                    await _logger.WarningAsync(text, exception);
                    break;
                default:
                    await _logger.InformationAsync(text, exception);
                    break;
            }
        }
        catch
        {
            //nothing more can be done
        }
    }

    /// <summary>
    /// Raise an alert about a payment
    /// </summary>
    /// <param name="alertCode">Alert code</param>
    /// <param name="payment">Payment record</param>
    /// <param name="order">Order</param>
    /// <param name="message">Sentence for the merchant</param>
    /// <param name="goPayValues">GoPay's own values</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task RaiseAlertAsync(string alertCode, GoPayPayment payment, Order order, string message, string goPayValues)
    {
        await _alertService.RaiseAsync(alertCode, new GoPayAlertContext
        {
            Message = message,
            StoreId = payment.StoreId,
            Order = order,
            GoPayPaymentId = payment.GoPayPaymentId,
            GoPayDetails = goPayValues
        });
    }

    #endregion

    #region Order and record

    /// <summary>
    /// Get an order as it is in the database now. nopCommerce's order service keeps an order for the whole request
    /// and would hand out a copy that does not show what another request has done meanwhile
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the order; null when there is none
    /// </returns>
    private async Task<Order> GetOrderAsync(int orderId)
    {
        return await _orderRepository.Table.FirstOrDefaultAsync(order => order.Id == orderId);
    }

    /// <summary>
    /// Get the position of a state in the life of a payment (GoPay documents that a payment only moves forward)
    /// </summary>
    /// <param name="state">GoPay payment state</param>
    /// <returns>Position; null for a state the plugin does not know</returns>
    private static int? GetStateOrder(string state)
    {
        return state switch
        {
            GoPayDefaults.PaymentState.CREATED => 0,
            GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN => 1,
            GoPayDefaults.PaymentState.AUTHORIZED => 2,
            GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.CANCELED or GoPayDefaults.PaymentState.TIMEOUTED => 3,
            GoPayDefaults.PaymentState.PARTIALLY_REFUNDED => 4,
            GoPayDefaults.PaymentState.REFUNDED => 5,
            _ => null
        };
    }

    /// <summary>
    /// Get a value indicating whether a state means that the payment was paid
    /// </summary>
    /// <param name="state">GoPay payment state</param>
    /// <returns>True for a paid payment, refunded or not</returns>
    private static bool IsPaidState(string state)
    {
        return state is GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.PARTIALLY_REFUNDED or GoPayDefaults.PaymentState.REFUNDED;
    }

    /// <summary>
    /// Get a value indicating whether an order waits for being paid
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>True for an unpaid order that is neither cancelled nor deleted</returns>
    private static bool IsUnpaid(Order order)
    {
        return order is not null && !order.Deleted && order.OrderStatus != OrderStatus.Cancelled &&
            order.PaymentStatus is PaymentStatus.Pending or PaymentStatus.Authorized;
    }

    /// <summary>
    /// Shorten a value of GoPay to the length of its column, so that an unexpected value cannot fail the check
    /// </summary>
    /// <param name="value">Value</param>
    /// <param name="length">Length of the column</param>
    /// <returns>Value</returns>
    private static string Shorten(string value, int length)
    {
        value = value?.Trim();

        return value is null || value.Length <= length ? value : value[..length];
    }

    /// <summary>
    /// Get a value indicating whether the payment GoPay reports is the one the shop created:
    /// the same payment, order number, amount and currency. Only the shop's own record decides
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="details">GoPay's answer</param>
    /// <returns>True when they match</returns>
    private static bool Matches(GoPayPayment payment, PaymentDetails details)
    {
        return string.Equals(details.Id?.Trim(), payment.GoPayPaymentId?.Trim(), StringComparison.OrdinalIgnoreCase) &&
            string.Equals((details.OrderNumber ?? string.Empty).Trim(), (payment.OrderNumber ?? string.Empty).Trim(), StringComparison.Ordinal) &&
            details.Amount == payment.AmountInMinorUnits &&
            string.Equals(details.Currency?.Trim(), payment.CurrencyCode?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Get a value indicating whether the last answer stored with a payment reports a failed attempt to pay
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <returns>True when the stored answer has a failed charge</returns>
    private static bool HasFailedCharge(GoPayPayment payment)
    {
        try
        {
            return GoPayJson.TryParse(payment.LastResponse, out var json) &&
                (GoPayJson.ToObject<PaymentDetails>(json, true)?.Charge?.Failed ?? false);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Store GoPay's answer with the record of the payment. The record is read again right before it is written, because
    /// GoPay took its time to answer and nopCommerce writes the whole row. An answer that is older than what is stored
    /// (another request asked later and wrote earlier) does not put the state back
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="details">GoPay's answer</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the record as stored, whether the answer was stored and whether the stored state changed
    /// </returns>
    private async Task<(GoPayPayment Payment, bool Stored, bool StateChanged)> StoreAnswerAsync(GoPayPayment payment, PaymentDetails details)
    {
        var current = await _paymentRecordService.GetByIdAsync(payment.Id) ?? payment;
        var previousState = current.State;
        var state = Shorten(details.State, GoPayDefaults.ColumnLength.State);

        var stored = !(GetStateOrder(state) < GetStateOrder(previousState));
        if (stored)
        {
            current.State = state;
            current.LastResponse = details.Json ?? current.LastResponse;

            var paymentInstrument = Shorten(details.Charge?.PaymentInstrument?.PaymentInstrument, GoPayDefaults.ColumnLength.PaymentInstrument);
            if (!string.IsNullOrEmpty(paymentInstrument))
                current.PaymentInstrument = paymentInstrument;
            if (!string.IsNullOrWhiteSpace(details.Charge?.FailReason))
                current.FailReason = details.Charge.FailReason.Trim();
        }

        current.LastCheckedOnUtc = DateTime.UtcNow;
        await _paymentRecordService.UpdateAsync(current);

        return (current, stored, !string.Equals(current.State, previousState, StringComparison.Ordinal));
    }

    #endregion

    #region Notes

    /// <summary>
    /// Write the note about the state of a payment that does not change its order: every state except the paid ones.
    /// The order stays as it is; in particular it is never cancelled, so an unpaid order can be paid again
    /// </summary>
    /// <param name="payment">Payment record with the state stored</param>
    /// <param name="chargeFailed">Whether GoPay reports a failed attempt to pay</param>
    /// <param name="goPayValues">GoPay's own values</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when this call wrote the note
    /// </returns>
    private async Task<bool> WriteStateNoteAsync(GoPayPayment payment, bool chargeFailed, string goPayValues, string source)
    {
        //the note "payment created" is written when the payment is created
        if (payment.State == GoPayDefaults.PaymentState.CREATED)
            return false;

        //an order that was paid by another payment or by hand, or that was cancelled, is not told to be payable
        var unpaid = IsUnpaid(await GetOrderAsync(payment.OrderId));
        var resourceName = payment.State switch
        {
            GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN => unpaid
                ? "Plugins.Payments.GoPay.Sync.State.Waiting"
                : "Plugins.Payments.GoPay.Sync.State.Waiting.OrderClosed",
            GoPayDefaults.PaymentState.CANCELED when chargeFailed => unpaid
                ? "Plugins.Payments.GoPay.Sync.State.Failed"
                : "Plugins.Payments.GoPay.Sync.State.Failed.OrderClosed",
            GoPayDefaults.PaymentState.CANCELED => unpaid
                ? "Plugins.Payments.GoPay.Sync.State.Cancelled"
                : "Plugins.Payments.GoPay.Sync.State.Cancelled.OrderClosed",
            GoPayDefaults.PaymentState.TIMEOUTED => unpaid
                ? "Plugins.Payments.GoPay.Sync.State.Expired"
                : "Plugins.Payments.GoPay.Sync.State.Expired.OrderClosed",
            GoPayDefaults.PaymentState.AUTHORIZED => "Plugins.Payments.GoPay.Sync.State.Authorized",
            _ => "Plugins.Payments.GoPay.Sync.State.Unknown"
        };

        //a state the plugin does not act on is recorded and logged, never an error
        var logged = GetStateOrder(payment.State) is null || payment.State == GoPayDefaults.PaymentState.AUTHORIZED;

        var (written, _) = await _noteService.WriteOnceAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, payment.State), payment,
            await GetTextAsync(payment, resourceName), goPayValues,
            async note =>
            {
                if (logged)
                    await LogAsync(LogLevel.Warning, note, payment, source);
            });

        return written;
    }

    #endregion

    #region Paid

    /// <summary>
    /// Get the payment of an order that was paid before another one: GoPay reports it as paid, its money was not returned in full
    /// and its note says that it was dealt with. Two payments that become paid at the same moment are no such payments of each other
    /// </summary>
    /// <param name="payment">Payment record of the other one</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the GoPay payment identifier; null when there is no such payment
    /// </returns>
    private async Task<string> GetPaidBeforeAsync(GoPayPayment payment)
    {
        var others = (await _paymentRecordService.GetByOrderIdAsync(payment.OrderId))
            .Where(other => other.Id != payment.Id && other.State is GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.PARTIALLY_REFUNDED)
            .OrderBy(other => other.Id);
        foreach (var other in others)
        {
            if (await _claimService.GetAsync(GoPayDefaults.GetNoteClaimKey(other.GoPayPaymentId, GoPayDefaults.PaymentState.PAID)) is not null)
                return other.GoPayPaymentId;
        }

        return null;
    }

    /// <summary>
    /// Get what a paid payment means for its order as the order is now, without changing anything
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="order">Order, read from the database</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the effect and, for a second payment, the payment the order was paid by
    /// </returns>
    private async Task<(PaidEffect Effect, string OtherPaymentId)> GetPaidEffectAsync(GoPayPayment payment, Order order)
    {
        if (order is null)
            return (PaidEffect.OrderNotPayable, null);

        //the order was marked as paid with this payment: by this request's predecessor, or by a request that died right after
        var paid = order.PaymentStatus is PaymentStatus.Paid or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded;
        var paidBy = order.CaptureTransactionId?.Trim();
        if (paid && string.Equals(paidBy, payment.GoPayPaymentId, StringComparison.OrdinalIgnoreCase))
            return (PaidEffect.PaidByThisPayment, null);

        if (order.Deleted || order.OrderStatus == OrderStatus.Cancelled)
            return (PaidEffect.OrderNotPayable, null);

        if (paid && !string.IsNullOrEmpty(paidBy))
        {
            var payments = await _paymentRecordService.GetByOrderIdAsync(order.Id);
            if (payments.Any(other => other.Id != payment.Id && string.Equals(other.GoPayPaymentId, paidBy, StringComparison.OrdinalIgnoreCase)))
                return (PaidEffect.SecondPayment, paidBy);
        }

        //paid by hand in admin (a partly refunded order was paid as well, although nopCommerce would let it be marked again)
        var paidOtherwise = order.PaymentStatus is PaymentStatus.Paid or PaymentStatus.PartiallyRefunded;
        if (!paidOtherwise && !_orderProcessingService.CanMarkOrderAsPaid(order))
            return (PaidEffect.OrderNotPayable, null);

        //money of another payment arrived before, while the order was paid by hand, or cancelled and restored since
        var otherPaymentId = await GetPaidBeforeAsync(payment);
        if (otherPaymentId is not null)
            return (PaidEffect.SecondPayment, otherPaymentId);

        return (paidOtherwise ? PaidEffect.PaidOtherwise : PaidEffect.Markable, null);
    }

    /// <summary>
    /// Mark the order of a paid payment as paid. Only the request that got the claim of the order comes here.
    /// The order is read from the database, checked, and marked through nopCommerce's own operation, which changes
    /// the statuses, writes its note, publishes its events and queues its e-mails. GoPay's payment identifier goes
    /// to the transaction field of the order with the same write that saves "paid"
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the effect, the order, the other payment of a second payment and whether the order was marked now
    /// </returns>
    private async Task<(PaidEffect Effect, Order Order, string OtherPaymentId, bool Marked)> MarkAsPaidAsync(GoPayPayment payment)
    {
        var order = await GetOrderAsync(payment.OrderId);
        var (effect, otherPaymentId) = await GetPaidEffectAsync(payment, order);

        if (IsBeingMarked(effect, order))
        {
            //the request before died right after it had saved "paid". nopCommerce moves a paid order on before it publishes its event
            //and queues its e-mails, so nothing of that was done: it is repeated as a whole. Only the copy in memory is unpaid
            order.PaymentStatus = PaymentStatus.Pending;
        }
        else if (effect != PaidEffect.Markable)
            return (effect, order, otherPaymentId, false);

        order.CaptureTransactionId = payment.GoPayPaymentId;
        await _orderProcessingService.MarkOrderAsPaidAsync(order);

        return (PaidEffect.PaidByThisPayment, order, null, true);
    }

    /// <summary>
    /// Get a value indicating whether an order is being marked as paid by its payment: "paid" is saved and nopCommerce has not moved
    /// the order on yet. An order stays so only when the request that was marking it died
    /// </summary>
    /// <param name="effect">What the paid payment means for the order</param>
    /// <param name="order">Order</param>
    /// <returns>True when the marking is not finished</returns>
    private static bool IsBeingMarked(PaidEffect effect, Order order)
    {
        return effect == PaidEffect.PaidByThisPayment && order.PaymentStatus == PaymentStatus.Paid && order.OrderStatus == OrderStatus.Pending;
    }

    /// <summary>
    /// Mark the order of a paid payment as paid, or find out what the payment means for an order that is not to be marked.
    /// Any number of requests may come here; the one that gets the claim of the order marks it. Another one takes what the order
    /// itself shows at once. Otherwise it waits for the owner of the claim, for a short time: the return and the notification
    /// of one payment usually arrive together, and the one that lost should not report an unpaid order
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="claimKey">Key of the claim of the order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the effect, the order, the other payment of a second payment, the claim when this request has it,
    /// and whether the order was marked now
    /// </returns>
    private async Task<(PaidEffect Effect, Order Order, string OtherPaymentId, GoPayClaim Claim, bool Marked)> ApplyToOrderAsync(GoPayPayment payment, string claimKey)
    {
        var giveUpOnUtc = DateTime.UtcNow + ClaimWaitTime;
        while (true)
        {
            //with every turn: the owner gives the claim up when the order was not to be marked by its payment
            if (await _claimService.TryClaimAsync(claimKey, payment.OrderId))
            {
                var ownClaim = await _claimService.GetAsync(claimKey);
                var (ownEffect, ownOrder, ownOtherPaymentId, marked) = await MarkAsPaidAsync(payment);

                return (ownEffect, ownOrder, ownOtherPaymentId, ownClaim, marked);
            }

            //the claim first: when it is completed, the order read after it shows what its owner did
            var completed = (await _claimService.GetAsync(claimKey))?.CompletedOnUtc is not null;
            var order = await GetOrderAsync(payment.OrderId);
            var (effect, otherPaymentId) = await GetPaidEffectAsync(payment, order);

            //the order shows it, whoever has the claim
            if (effect is PaidEffect.SecondPayment or PaidEffect.OrderNotPayable ||
                (effect == PaidEffect.PaidByThisPayment && (completed || !IsBeingMarked(effect, order))))
            {
                return (effect, order, otherPaymentId, null, false);
            }

            //the claim of an order is used once: an order that could be marked again is not marked by a later payment
            if (completed)
                return (effect == PaidEffect.PaidOtherwise ? PaidEffect.PaidOtherwise : PaidEffect.OrderNotPayable, order, null, null, false);

            if (DateTime.UtcNow >= giveUpOnUtc)
                return (PaidEffect.InProgress, order, null, null, false);

            await Task.Delay(ClaimWaitStep);
        }
    }

    /// <summary>
    /// Get the sentence about a payment its order was marked as paid by. The merchant can have edited the order after the payment
    /// was created; then what was paid differs from the total of the order, and the merchant has to settle the difference
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the sentence and the alert code; no code when the amounts are the same
    /// </returns>
    private async Task<(string Sentence, string AlertCode)> GetPaidSentenceAsync(GoPayPayment payment, Order order)
    {
        if (await _currencyService.IsForOrderTotalAsync(payment, order))
            return (await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.State.Paid"), null);

        var total = (await _currencyService.GetAmountAsync(order.OrderTotal, payment.Rate, payment.CurrencyCode)).Amount;

        return (await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.State.Paid.OtherAmount",
            GoPayCurrencyService.Format(_currencyService.FromMinorUnits(payment.AmountInMinorUnits), payment.CurrencyCode),
            GoPayCurrencyService.Format(total, payment.CurrencyCode)), GoPayDefaults.AlertCode.PAYMENT_MISMATCH);
    }

    /// <summary>
    /// Bring the order in step with a paid payment. The claim "paid" is per order: of any number of requests, for this
    /// payment or for another payment of the order, one marks the order. The others record what they found:
    /// nothing for a repeated signal, a note and an alert for a second payment or for an order that cannot become paid,
    /// a note for an order paid by hand
    /// </summary>
    /// <param name="result">Result of the check</param>
    /// <param name="payment">Payment record with the state stored</param>
    /// <param name="goPayValues">GoPay's own values</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task ApplyPaidAsync(GoPaySyncResult result, GoPayPayment payment, string goPayValues, string source)
    {
        //one note about the payment being paid, whether it is seen as paid or, later, as refunded
        var noteKey = GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, GoPayDefaults.PaymentState.PAID);
        if ((await _claimService.GetAsync(noteKey))?.CompletedOnUtc is not null)
        {
            //a payment is dealt with once: an order that was cancelled then and is restored now is not marked by a repeated signal
            result.Order = await GetOrderAsync(payment.OrderId) ?? result.Order;

            return;
        }

        var claimKey = GoPayDefaults.GetPaidClaimKey(payment.OrderId);
        var (effect, order, otherPaymentId, claim, marked) = await ApplyToOrderAsync(payment, claimKey);
        result.MarkedAsPaid = marked;
        result.Changed |= marked;
        result.Order = order ?? result.Order;

        if (effect == PaidEffect.InProgress)
        {
            //the owner of the claim is slow or died. Its claim is taken over once it is old enough, so the signal has to come again
            result.Outcome = GoPaySyncOutcome.NotChecked;
            result.Failure = GoPaySyncFailure.EffectInProgress;
            result.Message = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.InProgress", payment.GoPayPaymentId, goPayValues);
            await LogAsync(LogLevel.Warning, result.Message, payment, source);

            return;
        }

        var (sentence, alertCode) = effect switch
        {
            PaidEffect.PaidByThisPayment => await GetPaidSentenceAsync(payment, order),
            PaidEffect.OrderNotPayable => (await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable"),
                GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED),
            PaidEffect.SecondPayment => (await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment", otherPaymentId),
                GoPayDefaults.AlertCode.SECOND_PAYMENT),
            _ => (await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.State.Paid.AlreadyPaid"), (string)null)
        };

        //the note, with its alert, before the claim of the order is completed or given up: whoever comes next can rely on the note
        var (written, _) = await _noteService.WriteOnceAsync(noteKey, payment, sentence, goPayValues,
            async _ =>
            {
                if (alertCode is not null)
                    await RaiseAlertAsync(alertCode, payment, order, sentence, goPayValues);
            });
        result.Changed |= written;

        //an order that carries this payment is done, whoever marked it. An order that was not marked can be, by another payment of it
        if (effect == PaidEffect.PaidByThisPayment)
            await _claimService.CompleteAsync(claimKey);
        else
            await _claimService.ReleaseAsync(claim);
    }

    #endregion

    #region Refunds

    /// <summary>
    /// Get a value indicating whether GoPay is to be asked for the refunds of a paid payment. It is asked when the payment
    /// is reported as refunded, when the shop waits for a refund, and when the signal can be about a refund
    /// (an event, a webhook, the admin button); the return and the notification of a payment that was just paid do not ask
    /// </summary>
    /// <param name="payment">Payment record with the state stored</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the refunds are to be read
    /// </returns>
    private async Task<bool> NeedsRefundsAsync(GoPayPayment payment, string source)
    {
        if (payment.State is GoPayDefaults.PaymentState.PARTIALLY_REFUNDED or GoPayDefaults.PaymentState.REFUNDED)
            return true;

        if (source is GoPayDefaults.SignalSource.EVENT_LOG or GoPayDefaults.SignalSource.WEBHOOK or GoPayDefaults.SignalSource.ADMIN)
            return true;

        return (await _refundRecordService.GetByPaymentRecordIdAsync(payment.Id)).Any(GoPayRefundRecordService.IsWaiting);
    }

    /// <summary>
    /// Bring the order in step with the refunds of a paid payment: GoPay is asked for all of them and each one is
    /// recorded on the order once (see <see cref="GoPayRefundService.ApplyAsync"/>)
    /// </summary>
    /// <param name="result">Result of the check</param>
    /// <param name="payment">Payment record with the state stored</param>
    /// <param name="credentials">Credentials of the account the payment was created with</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task ApplyRefundsAsync(GoPaySyncResult result, GoPayPayment payment, GoPayCredentials credentials, string source)
    {
        if (!await NeedsRefundsAsync(payment, source))
            return;

        IList<RefundDetails> refunds;
        try
        {
            refunds = await _goPayHttpClient.GetRefundsAsync(credentials, payment.GoPayPaymentId, payment.OrderId);
        }
        catch (GoPayApiException exception)
        {
            await HandleFailedRequestAsync(result, exception, source);

            return;
        }

        var (changed, inProgress) = await _refundService.ApplyAsync(payment, refunds ?? new List<RefundDetails>());
        result.Changed |= changed;
        if (changed)
            result.Order = await GetOrderAsync(payment.OrderId) ?? result.Order;

        if (!inProgress)
            return;

        //another request is recording refunds on the order and was not seen to finish: the signal has to come again
        result.Outcome = GoPaySyncOutcome.NotChecked;
        result.Failure = GoPaySyncFailure.EffectInProgress;
        result.Message = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.RefundInProgress", payment.GoPayPaymentId);
        await LogAsync(LogLevel.Warning, result.Message, payment, source);
    }

    #endregion

    #region Refusals and failures

    /// <summary>
    /// End the check without having asked GoPay
    /// </summary>
    /// <param name="result">Result of the check</param>
    /// <param name="outcome">How the check ends</param>
    /// <param name="failure">Why</param>
    /// <param name="message">Sentence for the merchant</param>
    /// <param name="level">Level of the log entry</param>
    /// <param name="source">Where the signal came from</param>
    /// <param name="exception">Exception, when there is one</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task EndAsync(GoPaySyncResult result, GoPaySyncOutcome outcome, GoPaySyncFailure failure, string message, LogLevel level,
        string source, Exception exception = null)
    {
        result.Outcome = outcome;
        result.Failure = failure;
        result.Message = message;
        await LogAsync(level, message, result.Payment, source, exception);
    }

    /// <summary>
    /// End the check after GoPay refused the request or did not answer. Nothing changes on the order.
    /// Rejected credentials are recorded with the account, which takes the payment option out of the checkout,
    /// and the merchant is alerted once, not with every signal
    /// </summary>
    /// <param name="result">Result of the check</param>
    /// <param name="exception">What GoPay answered</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task HandleFailedRequestAsync(GoPaySyncResult result, GoPayApiException exception, string source)
    {
        var payment = result.Payment;
        if (exception.CredentialsRejected)
        {
            var news = await _accountStateService.SetCredentialsRejectedAsync(payment.IsProduction, payment.GoId, exception.GoPayDetails);

            var environment = await _localeService.GetEnvironmentNameAsync(payment);
            result.Outcome = GoPaySyncOutcome.NotChecked;
            result.Failure = GoPaySyncFailure.CredentialsRejected;
            result.Message = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.CredentialsRejected",
                payment.GoPayPaymentId, environment, payment.GoId, exception.GoPayDetails);

            if (!news)
                await LogAsync(LogLevel.Error, result.Message, payment, source);
            else
            {
                await RaiseAlertAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, payment, result.Order,
                    await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Alert.CredentialsRejected", environment, payment.GoId), exception.GoPayDetails);
            }

            return;
        }

        if (exception.NoAnswer)
        {
            await EndAsync(result, GoPaySyncOutcome.NotChecked, GoPaySyncFailure.NoAnswer,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.NoAnswer", payment.GoPayPaymentId, exception.GoPayDetails),
                LogLevel.Warning, source);

            return;
        }

        //GoPay does not know the payment under this account: asking again gets the same answer
        if (exception.StatusCode == StatusCodes.Status404NotFound)
        {
            await EndAsync(result, GoPaySyncOutcome.NotChecked, GoPaySyncFailure.PaymentNotFound,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.PaymentNotFound", payment.GoPayPaymentId,
                    await _localeService.GetEnvironmentNameAsync(payment), payment.GoId, exception.GoPayDetails),
                LogLevel.Error, source);

            return;
        }

        await EndAsync(result, GoPaySyncOutcome.NotChecked, GoPaySyncFailure.GoPayError,
            await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.GoPayError", payment.GoPayPaymentId, exception.GoPayDetails),
            LogLevel.Error, source);
    }

    /// <summary>
    /// End the check for a payment that GoPay reports differently from what the shop created. Nothing changes on the order;
    /// one note is written and the merchant is alerted
    /// </summary>
    /// <param name="result">Result of the check</param>
    /// <param name="details">GoPay's answer</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task HandleMismatchAsync(GoPaySyncResult result, PaymentDetails details)
    {
        var payment = result.Payment;
        var expected = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.Payment", payment.GoPayPaymentId, payment.OrderNumber,
            payment.AmountInMinorUnits.ToString(CultureInfo.InvariantCulture), payment.CurrencyCode);
        var reported = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.Payment", details.Id, details.OrderNumber,
            details.Amount.ToString(CultureInfo.InvariantCulture), details.Currency);
        if (!string.IsNullOrWhiteSpace(details.State))
            reported = $"{reported}, {await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Values.State", details.State.Trim())}";
        var sentence = await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Mismatch", expected);

        //only the time of the check is stored: an answer that is not about the payment of this order is not kept with it
        var current = await _paymentRecordService.GetByIdAsync(payment.Id) ?? payment;
        current.LastCheckedOnUtc = DateTime.UtcNow;
        await _paymentRecordService.UpdateAsync(current);
        result.Payment = current;

        var (written, note) = await _noteService.WriteOnceAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, MISMATCH_NOTE), payment, sentence, reported,
            async _ => await RaiseAlertAsync(GoPayDefaults.AlertCode.PAYMENT_MISMATCH, payment, result.Order, sentence, reported));

        result.Outcome = GoPaySyncOutcome.Refused;
        result.Failure = GoPaySyncFailure.PaymentMismatch;
        result.Message = note;
        result.Changed = written;
    }

    #endregion

    /// <summary>
    /// Do the status check; see <see cref="SynchronizeAsync(string, string)"/>
    /// </summary>
    /// <param name="result">Result of the check, filled in as the check goes on</param>
    /// <param name="goPayPaymentId">GoPay payment identifier</param>
    /// <param name="source">Where the signal came from</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task SynchronizeAsync(GoPaySyncResult result, string goPayPaymentId, string source)
    {
        //1. the record of the payment; a signal about a payment the shop does not know changes nothing
        var payment = await _paymentRecordService.GetByGoPayPaymentIdAsync(goPayPaymentId?.Trim());
        if (payment is null)
            return;

        result.Payment = payment;
        result.Order = await GetOrderAsync(payment.OrderId);
        if (result.Order is null)
        {
            await EndAsync(result, GoPaySyncOutcome.Refused, GoPaySyncFailure.OrderNotFound,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Refused.OrderNotFound", payment.GoPayPaymentId, payment.OrderId),
                LogLevel.Error, source);

            return;
        }

        //an order of another payment method is never touched, not even with a note
        if (!string.Equals(result.Order.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
        {
            await EndAsync(result, GoPaySyncOutcome.Refused, GoPaySyncFailure.ForeignPaymentMethod,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.Refused.ForeignPaymentMethod", payment.GoPayPaymentId,
                    result.Order.CustomOrderNumber, result.Order.PaymentMethodSystemName),
                LogLevel.Warning, source);

            return;
        }

        //2. GoPay is asked with the credentials of the environment and the GoID the payment was created with,
        //whatever is active now
        var credentials = await _settingsProvider.GetCredentialsAsync(payment.StoreId, payment.IsProduction, payment.GoId);
        if (credentials is null)
        {
            await EndAsync(result, GoPaySyncOutcome.NotChecked, GoPaySyncFailure.CredentialsMissing,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.CredentialsMissing", payment.GoPayPaymentId,
                    await _localeService.GetEnvironmentNameAsync(payment), payment.GoId),
                LogLevel.Error, source);

            return;
        }

        PaymentDetails details;
        try
        {
            details = await _goPayHttpClient.GetPaymentAsync(credentials, payment.GoPayPaymentId, payment.OrderId);
        }
        catch (GoPayApiException exception)
        {
            await HandleFailedRequestAsync(result, exception, source);

            return;
        }

        if (string.IsNullOrWhiteSpace(details?.State))
        {
            await EndAsync(result, GoPaySyncOutcome.NotChecked, GoPaySyncFailure.GoPayError,
                await GetTextAsync(payment, "Plugins.Payments.GoPay.Sync.NotChecked.NoState", payment.GoPayPaymentId),
                LogLevel.Error, source);

            return;
        }

        //3. the payment GoPay reports must be the one the shop created for this order
        if (!Matches(payment, details))
        {
            await HandleMismatchAsync(result, details);

            return;
        }

        //4. the state is stored first; the effects follow from what is stored and each of them is applied once.
        //A request that dies in between leaves its effects to the next signal
        (payment, var stored, var stateChanged) = await StoreAnswerAsync(payment, details);
        result.Payment = payment;
        result.State = payment.State;
        result.ChargeFailed = stored ? details.Charge?.Failed ?? false : HasFailedCharge(payment);
        result.Changed = stateChanged;
        result.Outcome = GoPaySyncOutcome.Synchronized;

        var goPayValues = await GetGoPayValuesAsync(payment);
        if (IsPaidState(payment.State))
        {
            //a refunded payment was paid first: an order that missed that is marked as paid before its refunds are recorded
            await ApplyPaidAsync(result, payment, goPayValues, source);
            if (result.Outcome == GoPaySyncOutcome.Synchronized)
                await ApplyRefundsAsync(result, payment, credentials, source);
        }
        else
            result.Changed |= await WriteStateNoteAsync(payment, result.ChargeFailed, goPayValues, source);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Ask GoPay for the current state of a payment and bring its order in step with it.
    /// 1. The record of the payment is found; without one nothing happens. An order whose payment method is not this plugin is never touched.
    /// 2. GoPay is asked with the credentials of the environment and the GoID stored on the record.
    /// 3. The order number, the amount and the currency are compared with the record; on a mismatch nothing changes and the merchant is alerted.
    /// 4. The new state is stored and each effect on the order is applied at most once (see <see cref="GoPayClaimService"/>):
    /// one note per payment and state, and the order marked as paid by one request only, whatever number of signals
    /// and payments of the order arrive.
    /// For a paid payment the refunds GoPay knows are recorded on the order, each of them once.
    /// An order is never cancelled.
    /// This method does not throw
    /// </summary>
    /// <param name="goPayPaymentId">GoPay payment identifier</param>
    /// <param name="source">Where the signal came from, one of <see cref="GoPayDefaults.SignalSource"/></param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result of the status check
    /// </returns>
    public virtual async Task<GoPaySyncResult> SynchronizeAsync(string goPayPaymentId, string source)
    {
        var result = new GoPaySyncResult { Outcome = GoPaySyncOutcome.UnknownPayment };
        try
        {
            await SynchronizeAsync(result, goPayPaymentId, source);
        }
        catch (Exception exception)
        {
            //whatever failed, the caller gets an answer and the signal should come again. A claim this request holds
            //stays uncompleted and is taken over by a later signal
            result.Outcome = GoPaySyncOutcome.NotChecked;
            result.Failure = GoPaySyncFailure.Error;
            try
            {
                result.Message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.NotChecked.Error",
                    result.Payment?.StoreId ?? 0, goPayPaymentId, exception.Message);
            }
            catch
            {
                result.Message = exception.Message;
            }

            await LogAsync(LogLevel.Error, result.Message, result.Payment, source, exception);
        }

        return result;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the longest time a request waits for another request that is marking the same order as paid
    /// </summary>
    protected virtual TimeSpan ClaimWaitTime => GoPayDefaults.ClaimWaitTime;

    /// <summary>
    /// Gets the time between two looks at whether the other request has finished
    /// </summary>
    protected virtual TimeSpan ClaimWaitStep => GoPayDefaults.ClaimWaitStep;

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents what a paid payment means for its order
    /// </summary>
    private enum PaidEffect
    {
        /// <summary>
        /// The order can be marked as paid
        /// </summary>
        Markable,

        /// <summary>
        /// The order is marked as paid with this payment
        /// </summary>
        PaidByThisPayment,

        /// <summary>
        /// The order is cancelled, deleted or otherwise cannot become paid: money was received for it
        /// </summary>
        OrderNotPayable,

        /// <summary>
        /// Another payment of the plugin was paid for the order before: money was received twice
        /// </summary>
        SecondPayment,

        /// <summary>
        /// The order was marked as paid without the plugin (by hand in admin)
        /// </summary>
        PaidOtherwise,

        /// <summary>
        /// Another request has the claim of the order and was not seen to finish
        /// </summary>
        InProgress
    }

    #endregion
}

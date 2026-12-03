using System.Globalization;
using Microsoft.AspNetCore.Http;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Payments;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for refunds. GoPay never completes a refund at once: a request is only accepted, and the order
/// is changed later, by the status check, when GoPay reports the refund as settled
/// </summary>
public class GoPayRefundService
{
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
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly ILogger _logger;
    private readonly IOrderProcessingService _orderProcessingService;
    private readonly IRepository<Order> _orderRepository;

    #endregion

    #region Ctor

    public GoPayRefundService(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayClaimService claimService,
        GoPayCurrencyService currencyService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayNoteService noteService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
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
        _settingsProvider = settingsProvider;
        _logger = logger;
        _orderProcessingService = orderProcessingService;
        _orderRepository = orderRepository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a text for the merchant in the default language of the store of the payment
    /// </summary>
    /// <param name="storeId">Store identifier</param>
    /// <param name="resourceName">Resource name</param>
    /// <param name="arguments">Values for the placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    private async Task<string> GetTextAsync(int storeId, string resourceName, params object[] arguments)
    {
        return await _localeService.GetMerchantTextAsync(resourceName, storeId, arguments);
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
    /// Get the result of a request that GoPay did not accept, or that it is not known whether GoPay took
    /// </summary>
    /// <param name="message">Sentence for the merchant</param>
    /// <returns>Result</returns>
    private static GoPayRefundRequestResult NotAccepted(string message)
    {
        return new GoPayRefundRequestResult { Message = message };
    }

    /// <summary>
    /// Get an order as it is in the database now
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
    /// Get GoPay's own values about a refund, to be put after the plain sentence
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="refundId">GoPay refund identifier</param>
    /// <param name="state">Refund state as GoPay sent it</param>
    /// <param name="amountInMinorUnits">Amount in minor units</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the values
    /// </returns>
    private async Task<string> GetGoPayValuesAsync(GoPayPayment payment, string refundId, string state, long amountInMinorUnits)
    {
        return await GetTextAsync(payment.StoreId, "Plugins.Payments.GoPay.Refund.Values", refundId, state,
            amountInMinorUnits.ToString(CultureInfo.InvariantCulture), payment.CurrencyCode);
    }

    /// <summary>
    /// Get the sentence that tells the merchant why GoPay did not take a refund request, or that it is not known whether it did,
    /// chosen from what the plugin knows and followed by GoPay's own answer
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="order">Order</param>
    /// <param name="exception">What GoPay answered</param>
    /// <param name="isPart">Whether less than what is left of the payment was asked for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the sentence
    /// </returns>
    private async Task<string> GetRefusalAsync(GoPayPayment payment, Order order, GoPayApiException exception, bool isPart)
    {
        var storeId = payment.StoreId;
        if (exception.CredentialsRejected)
        {
            //as everywhere else: the account leaves the checkout and the merchant is alerted once
            if (await _accountStateService.SetCredentialsRejectedAsync(payment.IsProduction, payment.GoId, exception.GoPayDetails))
            {
                await _alertService.RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
                {
                    StoreId = storeId,
                    Order = order,
                    GoPayPaymentId = payment.GoPayPaymentId,
                    GoPayDetails = exception.GoPayDetails
                });
            }

            return await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.CredentialsRejected",
                await _localeService.GetEnvironmentNameAsync(payment), payment.GoId, exception.GoPayDetails);
        }

        if (exception.NoAnswer)
            return await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Failed.NoAnswer", exception.GoPayDetails);

        //only an answer 4xx is a refusal. An error on GoPay's side, or an answer that reports success and cannot be read, says nothing
        //about the refund; what is wrong with the latter is in the message, as such an answer has no words of GoPay
        if (exception.StatusCode is < 400 or >= 500)
        {
            return await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Failed.Unclear",
                exception.StatusCode < 400 ? exception.Message : exception.GoPayDetails);
        }

        if (exception.StatusCode == StatusCodes.Status409Conflict)
        {
            if (payment.State is not (GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.PARTIALLY_REFUNDED))
                return await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.State", exception.GoPayDetails);

            return isPart
                ? await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.Part", exception.GoPayDetails)
                : await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.Amount", exception.GoPayDetails);
        }

        return await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.GoPayError", exception.GoPayDetails);
    }

    /// <summary>
    /// Ask GoPay for a refund; see <see cref="RequestRefundAsync(RefundPaymentRequest)"/>
    /// </summary>
    /// <param name="request">Request of nopCommerce</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    private async Task<GoPayRefundRequestResult> AskGoPayAsync(RefundPaymentRequest request)
    {
        var order = request.Order;
        var storeId = order.StoreId;

        //the payment that paid the order is the one in its transaction field
        var payment = await _paymentRecordService.GetByGoPayPaymentIdAsync(order.CaptureTransactionId?.Trim());
        if (payment is null || payment.OrderId != order.Id)
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.NoPayment"));

        //the account the payment was created with, whatever is active now
        var credentials = await _settingsProvider.GetCredentialsAsync(payment.StoreId, payment.IsProduction, payment.GoId);
        if (credentials is null)
        {
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.CredentialsMissing",
                await _localeService.GetEnvironmentNameAsync(payment), payment.GoId));
        }

        //one request at a time: what is left is computed from the refunds that are stored, and this one is stored only after GoPay took it
        var claimKey = GoPayDefaults.GetRefundRequestClaimKey(order.Id);
        if (!await _claimService.TryClaimAsync(claimKey, order.Id))
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.InProgress"));

        var claim = await _claimService.GetAsync(claimKey);
        try
        {
            return await AskGoPayAsync(request, payment, credentials);
        }
        finally
        {
            await _claimService.ReleaseAsync(claim);
        }
    }

    /// <summary>
    /// Ask GoPay for a refund of a payment; see <see cref="RequestRefundAsync(RefundPaymentRequest)"/>.
    /// Only the request that holds the right to request refunds of the order comes here
    /// </summary>
    /// <param name="request">Request of nopCommerce</param>
    /// <param name="payment">Payment record</param>
    /// <param name="credentials">Credentials of the account the payment was created with</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result
    /// </returns>
    private async Task<GoPayRefundRequestResult> AskGoPayAsync(RefundPaymentRequest request, GoPayPayment payment, GoPayCredentials credentials)
    {
        var order = request.Order;
        var storeId = order.StoreId;

        //what is left: of the payment at GoPay, and of the order once the refunds GoPay has not confirmed yet are recorded.
        //A refund can have been recorded since nopCommerce read the order
        var storedOrder = await GetOrderAsync(order.Id) ?? order;
        var refunded = storedOrder.RefundedAmount;
        var refunds = (await _refundRecordService.GetByPaymentRecordIdAsync(payment.Id)).Where(GoPayRefundRecordService.Counts).ToList();
        var leftInMinorUnits = payment.AmountInMinorUnits - refunds.Sum(refund => refund.AmountInMinorUnits);
        var waiting = refunds.Where(GoPayRefundRecordService.IsWaiting)
            .Sum(refund => refund.OrderAmount ?? _currencyService.GetOrderAmount(refund.AmountInMinorUnits, payment.Rate));
        var left = storedOrder.OrderTotal - refunded - waiting;

        var primaryCurrencyCode = await _currencyService.GetPrimaryStoreCurrencyCodeAsync();
        if (leftInMinorUnits <= 0 || left <= decimal.Zero)
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.NothingLeft", GoPayCurrencyService.Format(waiting, primaryCurrencyCode)));

        //"Refund" of nopCommerce means all that is left
        var amount = request.IsPartialRefund ? request.AmountToRefund : left;
        if (amount <= decimal.Zero)
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.NoAmount"));

        if (amount > left)
        {
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.OverTheRest",
                GoPayCurrencyService.Format(amount, primaryCurrencyCode), GoPayCurrencyService.Format(left, primaryCurrencyCode),
                GoPayCurrencyService.Format(waiting, primaryCurrencyCode)));
        }

        //the last refund returns exactly what is left of the charged amount, so that no rounding residue stays at GoPay.
        //The rest of the order is not the rest of the payment when something was refunded with the offline buttons (it has not left GoPay)
        //or when the merchant edited the order
        var recorded = refunds.Where(GoPayRefundRecordService.IsRecordedOnOrder).Sum(refund => refund.OrderAmount ?? decimal.Zero);
        var isRest = amount == left && refunded <= recorded && await _currencyService.IsForOrderTotalAsync(payment, storedOrder);
        var amountInMinorUnits = isRest
            ? leftInMinorUnits
            : _currencyService.GetRefundAmountInMinorUnits(amount, payment.Rate, payment.CurrencyCode);
        if (amountInMinorUnits > leftInMinorUnits)
        {
            //less was paid than the order is for now: the order is refunded by what GoPay can return
            amountInMinorUnits = leftInMinorUnits;
            amount = Math.Min(amount, _currencyService.GetOrderAmount(amountInMinorUnits, payment.Rate));
        }

        if (amountInMinorUnits <= 0)
            return NotAccepted(await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Refused.NoAmount"));

        RefundDetails details;
        try
        {
            details = await _goPayHttpClient.CreateRefundAsync(credentials, payment.GoPayPaymentId, amountInMinorUnits, order.Id);
        }
        catch (GoPayApiException exception)
        {
            return NotAccepted(await GetRefusalAsync(payment, order, exception, amountInMinorUnits < leftInMinorUnits));
        }

        var refundId = details.Id.Trim();
        if (details.Amount > 0)
            amountInMinorUnits = details.Amount;

        try
        {
            var stored = await _refundRecordService.GetOrInsertAsync(new GoPayRefund
            {
                GoPayRefundId = Shorten(refundId, GoPayDefaults.ColumnLength.GoPayRefundId),
                PaymentRecordId = payment.Id,
                GoPayPaymentId = payment.GoPayPaymentId,
                OrderId = order.Id,
                AmountInMinorUnits = amountInMinorUnits,
                CurrencyCode = payment.CurrencyCode,
                OrderAmount = amount,
                State = GoPayDefaults.RefundState.REQUESTED,
                Origin = GoPayRefundOrigin.Shop,
                CreatedOnUtc = DateTime.UtcNow
            });

            //a status check that ran between GoPay's answer and this line has stored the refund as one issued at GoPay
            if (stored.Origin != GoPayRefundOrigin.Shop && stored.BookedOnUtc is null)
            {
                stored.Origin = GoPayRefundOrigin.Shop;
                stored.OrderAmount = amount;
                await _refundRecordService.UpdateAsync(stored);
            }
        }
        catch (Exception exception)
        {
            //GoPay has the request; the status check finds a refund it has no record of and records it on the order as well
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} The refund {refundId} of GoPay payment {payment.GoPayPaymentId} " +
                $"was requested, but the shop could not store it. Order: {order.Id}. {exception.Message}", exception);
        }

        var goPayAmount = GoPayCurrencyService.Format(_currencyService.FromMinorUnits(amountInMinorUnits), payment.CurrencyCode);
        var orderAmount = GoPayCurrencyService.Format(amount, primaryCurrencyCode);

        //the order shows the request until GoPay confirms it: nopCommerce writes no note of its own about a refund it was not told of
        try
        {
            var sentence = await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Note.Requested", refundId, goPayAmount, orderAmount);
            var state = Shorten(details.State, GoPayDefaults.ColumnLength.State) ?? GoPayDefaults.RefundState.REQUESTED;
            await _noteService.WriteAsync(payment, await _noteService.GetNoteAsync(payment, sentence,
                await GetGoPayValuesAsync(payment, refundId, state, amountInMinorUnits)));
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} The refund {refundId} of GoPay payment {payment.GoPayPaymentId} " +
                $"was requested, but its note could not be written. Order: {order.Id}. {exception.Message}", exception);
        }

        return new GoPayRefundRequestResult
        {
            Accepted = true,
            Message = string.Equals(payment.CurrencyCode, primaryCurrencyCode, StringComparison.OrdinalIgnoreCase)
                ? await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Accepted", goPayAmount, refundId)
                : await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Accepted.Converted", orderAmount, goPayAmount, refundId)
        };
    }

    /// <summary>
    /// Wait for the right to record refunds on an order: one request at a time adds to the refunded amount of an order
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the claim, to be released when done; null when another request kept it for too long
    /// </returns>
    private async Task<GoPayClaim> TryStartBookingAsync(int orderId)
    {
        var claimKey = GoPayDefaults.GetRefundBookingClaimKey(orderId);
        var giveUpOnUtc = DateTime.UtcNow + ClaimWaitTime;
        while (true)
        {
            if (await _claimService.TryClaimAsync(claimKey, orderId))
                return await _claimService.GetAsync(claimKey);

            if (DateTime.UtcNow >= giveUpOnUtc)
                return null;

            await Task.Delay(ClaimWaitStep);
        }
    }

    /// <summary>
    /// Record a settled refund on its order. Only the request that has the claim of the refund comes here.
    /// The order is read from the database and changed through nopCommerce's own offline refund, which changes the statuses,
    /// writes its note, publishes its event and queues its e-mails
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="refund">Refund record</param>
    /// <param name="refunds">All refunds of the payment as GoPay reports them</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task RecordAsync(GoPayPayment payment, GoPayRefund refund, IList<RefundDetails> refunds)
    {
        var storeId = payment.StoreId;
        var refundId = refund.GoPayRefundId;
        var order = await GetOrderAsync(payment.OrderId);
        var goPayAmount = GoPayCurrencyService.Format(_currencyService.FromMinorUnits(refund.AmountInMinorUnits), payment.CurrencyCode);
        var primaryCurrencyCode = await _currencyService.GetPrimaryStoreCurrencyCodeAsync();
        string sentence;

        //only the payment the order was paid by is refunded on the order; a second payment of the order, or a payment
        //that arrived for a cancelled order, is refunded at GoPay only
        var paidByThisPayment = order is not null && !order.Deleted &&
            order.PaymentStatus is PaymentStatus.Paid or PaymentStatus.PartiallyRefunded or PaymentStatus.Refunded &&
            string.Equals(order.CaptureTransactionId?.Trim(), payment.GoPayPaymentId, StringComparison.OrdinalIgnoreCase);
        if (!paidByThisPayment)
            sentence = await GetTextAsync(storeId, "Plugins.Payments.GoPay.Refund.Note.NotOnOrder", refundId, goPayAmount);
        else
        {
            //a request that died after nopCommerce had saved the refund left the amount the order had before it
            var recorded = refund.OrderRefundedAmountBefore is decimal before && order.RefundedAmount > before;
            var amount = refund.OrderAmount ?? decimal.Zero;
            if (!recorded)
            {
                var left = order.OrderTotal - order.RefundedAmount;
                amount = refund.Origin == GoPayRefundOrigin.Shop && refund.OrderAmount is decimal requested
                    ? requested
                    : _currencyService.GetOrderAmount(refund.AmountInMinorUnits, payment.Rate);

                //the refund that completes the payment takes exactly what is left of the order, so that no rounding residue stays there;
                //when the merchant edited the order, what is left of it is not what is left of the payment
                var settled = refunds.Where(item => item.State?.Trim() == GoPayDefaults.RefundState.SUCCESS).ToList();
                var others = (await _refundRecordService.GetByPaymentRecordIdAsync(payment.Id))
                    .Where(other => other.Id != refund.Id && other.BookedOnUtc is null &&
                        settled.Any(item => string.Equals(item.Id?.Trim(), other.GoPayRefundId, StringComparison.Ordinal)));
                if (settled.Sum(item => item.Amount) >= payment.AmountInMinorUnits && !others.Any() &&
                    await _currencyService.IsForOrderTotalAsync(payment, order))
                {
                    amount = left;
                }

                amount = Math.Min(amount, left);
                var isWhole = order.RefundedAmount == decimal.Zero && amount == order.OrderTotal && _orderProcessingService.CanRefundOffline(order);
                recorded = amount > decimal.Zero && (isWhole || _orderProcessingService.CanPartiallyRefundOffline(order, amount));
                if (recorded)
                {
                    refund.OrderAmount = amount;
                    refund.OrderRefundedAmountBefore = order.RefundedAmount;
                    await _refundRecordService.UpdateAsync(refund);

                    if (isWhole)
                        await _orderProcessingService.RefundOfflineAsync(order);
                    else
                        await _orderProcessingService.PartiallyRefundOfflineAsync(order, amount);
                }
            }

            var resourceName = (recorded, refund.Origin) switch
            {
                (true, GoPayRefundOrigin.Shop) => "Plugins.Payments.GoPay.Refund.Note.Settled",
                (true, _) => "Plugins.Payments.GoPay.Refund.Note.SettledAtGoPay",
                _ => "Plugins.Payments.GoPay.Refund.Note.NothingLeft"
            };
            sentence = await GetTextAsync(storeId, resourceName, refundId, goPayAmount, GoPayCurrencyService.Format(amount, primaryCurrencyCode));
        }

        //the note before the record says that the refund is dealt with: a request that dies in between leaves it to a later signal
        await _noteService.WriteAsync(payment, await _noteService.GetNoteAsync(payment, sentence,
            await GetGoPayValuesAsync(payment, refundId, GoPayDefaults.RefundState.SUCCESS, refund.AmountInMinorUnits)));

        refund.State = GoPayDefaults.RefundState.SUCCESS;
        refund.UpdatedOnUtc = DateTime.UtcNow;
        refund.BookedOnUtc = DateTime.UtcNow;
        await _refundRecordService.UpdateAsync(refund);
    }

    /// <summary>
    /// Record a settled refund on its order, once: whoever gets the claim of the refund records it.
    /// Only the request that holds the right to record refunds on the order comes here
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="refundId">GoPay refund identifier</param>
    /// <param name="refunds">All refunds of the payment as GoPay reports them</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains whether this call dealt with the refund, and whether another request has its claim and was not seen to finish
    /// </returns>
    private async Task<(bool Booked, bool InProgress)> BookAsync(GoPayPayment payment, string refundId, IList<RefundDetails> refunds)
    {
        var refund = await _refundRecordService.GetByGoPayRefundIdAsync(refundId);
        if (refund is null || refund.BookedOnUtc is not null)
            return (false, false);

        var claimKey = GoPayDefaults.GetRefundClaimKey(refundId);
        if (!await _claimService.TryClaimAsync(claimKey, payment.OrderId))
            return (false, true);

        var claim = await _claimService.GetAsync(claimKey);
        try
        {
            await RecordAsync(payment, refund, refunds);
        }
        catch
        {
            //the next signal can try again at once: a refund nopCommerce saved is told by the amount the order had before it
            await _claimService.ReleaseAsync(claim);
            throw;
        }

        await _claimService.CompleteAsync(claimKey);

        return (true, false);
    }

    /// <summary>
    /// Record that a refund failed at GoPay, once: a note on the order and an alert. The order stays as it was
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="refund">Refund record</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when this call wrote the note
    /// </returns>
    private async Task<bool> RecordFailureAsync(GoPayPayment payment, GoPayRefund refund)
    {
        //the note first: a request that dies after it leaves the stored state to the next signal, never the other way round
        var sentence = await GetTextAsync(payment.StoreId, "Plugins.Payments.GoPay.Refund.Note.Failed", refund.GoPayRefundId,
            GoPayCurrencyService.Format(_currencyService.FromMinorUnits(refund.AmountInMinorUnits), payment.CurrencyCode));
        var goPayValues = await GetGoPayValuesAsync(payment, refund.GoPayRefundId, GoPayDefaults.RefundState.FAILED, refund.AmountInMinorUnits);

        var (written, _) = await _noteService.WriteOnceAsync(GoPayDefaults.GetRefundFailedClaimKey(refund.GoPayRefundId), payment, sentence, goPayValues,
            async _ => await _alertService.RaiseAsync(GoPayDefaults.AlertCode.REFUND_FAILED, new GoPayAlertContext
            {
                Key = refund.GoPayRefundId,
                Message = sentence,
                StoreId = payment.StoreId,
                Order = await GetOrderAsync(payment.OrderId),
                GoPayPaymentId = payment.GoPayPaymentId,
                GoPayDetails = goPayValues
            }));

        if (refund.State != GoPayDefaults.RefundState.FAILED)
        {
            refund.State = GoPayDefaults.RefundState.FAILED;
            refund.UpdatedOnUtc = DateTime.UtcNow;
            await _refundRecordService.UpdateAsync(refund);
        }

        return written;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Ask GoPay to refund an order, in full or in part, for nopCommerce's "Refund" and "Partial refund" buttons.
    /// The amount the merchant typed is in the primary store currency; GoPay gets it in the currency of the payment,
    /// converted with the rate stored with the payment, and the last refund returns exactly what is left of the charged amount.
    /// GoPay only accepts a request: an accepted request is stored, gets a note on the order with GoPay's refund identifier,
    /// and the order becomes refunded when the status check sees the refund settled.
    /// This method does not throw
    /// </summary>
    /// <param name="request">Request of nopCommerce</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains whether GoPay accepted the request, and the sentence for the merchant
    /// </returns>
    public virtual async Task<GoPayRefundRequestResult> RequestRefundAsync(RefundPaymentRequest request)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(request?.Order);

            return await AskGoPayAsync(request);
        }
        catch (Exception exception)
        {
            try
            {
                await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} The refund of the order {request?.Order?.Id} could not be requested. {exception.Message}", exception);

                return NotAccepted(await GetTextAsync(request?.Order?.StoreId ?? 0, "Plugins.Payments.GoPay.Refund.Failed.Error", exception.Message));
            }
            catch
            {
                return NotAccepted(exception.Message);
            }
        }
    }

    /// <summary>
    /// Ask GoPay to refund an order, for a caller that changes the order at once when a refund is answered without an error:
    /// the payment method, which nopCommerce's own refund calls. See <see cref="RequestRefundAsync(RefundPaymentRequest)"/>.
    /// The result always carries one "error", also for an accepted request, so that such a caller leaves the order as it is.
    /// The plugin's replacement of nopCommerce's refund (<see cref="GoPayRefundButtonService"/>) does not come here.
    /// This method does not throw
    /// </summary>
    /// <param name="request">Request of nopCommerce</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result for nopCommerce
    /// </returns>
    public virtual async Task<RefundPaymentResult> RequestAsync(RefundPaymentRequest request)
    {
        var result = new RefundPaymentResult();
        result.AddError((await RequestRefundAsync(request)).Message);

        return result;
    }

    /// <summary>
    /// Bring an order in step with the refunds GoPay reports for the payment that paid it. Called by the status check only.
    /// A refund the shop has no record of (issued in the GoPay account) gets one. A settled refund is recorded on the order once,
    /// by nopCommerce's offline refund, with a note that carries GoPay's refund identifier. A failed refund leaves the order
    /// as it was, with one note and one alert. Refunds are told apart by GoPay's refund identifier
    /// </summary>
    /// <param name="payment">Payment record</param>
    /// <param name="refunds">All refunds of the payment as GoPay reports them</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains whether anything was changed, and whether a settled refund could not be recorded now
    /// because another request is recording refunds on the same order
    /// </returns>
    public virtual async Task<(bool Changed, bool InProgress)> ApplyAsync(GoPayPayment payment, IList<RefundDetails> refunds)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(refunds);

        var changed = false;
        var settled = new List<string>();
        foreach (var details in refunds.Where(item => !string.IsNullOrWhiteSpace(item?.Id)).OrderBy(item => item.CreatedAt).ThenBy(item => item.Id))
        {
            var refundId = details.Id.Trim();
            if (refundId.Length > GoPayDefaults.ColumnLength.GoPayRefundId)
                continue;

            var state = Shorten(details.State, GoPayDefaults.ColumnLength.State) ?? GoPayDefaults.RefundState.REQUESTED;
            var refund = await _refundRecordService.GetOrInsertAsync(new GoPayRefund
            {
                GoPayRefundId = refundId,
                PaymentRecordId = payment.Id,
                GoPayPaymentId = payment.GoPayPaymentId,
                OrderId = payment.OrderId,
                AmountInMinorUnits = details.Amount,
                CurrencyCode = payment.CurrencyCode,
                State = GoPayDefaults.RefundState.REQUESTED,
                Origin = GoPayRefundOrigin.GoPayAccount,
                CreatedOnUtc = details.CreatedAt ?? DateTime.UtcNow
            });

            //a refund of another payment is never recorded here
            if (refund.PaymentRecordId != payment.Id)
                continue;

            switch (state)
            {
                case GoPayDefaults.RefundState.SUCCESS:
                    if (refund.BookedOnUtc is null)
                        settled.Add(refundId);
                    break;

                case GoPayDefaults.RefundState.FAILED:
                    changed |= await RecordFailureAsync(payment, refund);
                    break;

                default:
                    if (refund.State != state && refund.BookedOnUtc is null)
                    {
                        refund.State = state;
                        refund.UpdatedOnUtc = DateTime.UtcNow;
                        await _refundRecordService.UpdateAsync(refund);
                    }

                    break;
            }
        }

        if (!settled.Any())
            return (changed, false);

        var booking = await TryStartBookingAsync(payment.OrderId);
        if (booking is null)
            return (changed, true);

        var inProgress = false;
        try
        {
            foreach (var refundId in settled)
            {
                var (booked, held) = await BookAsync(payment, refundId, refunds);
                changed |= booked;
                inProgress |= held;
            }
        }
        finally
        {
            await _claimService.ReleaseAsync(booking);
        }

        return (changed, inProgress);
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the longest time a request waits for another request that is recording refunds on the same order
    /// </summary>
    protected virtual TimeSpan ClaimWaitTime => GoPayDefaults.ClaimWaitTime;

    /// <summary>
    /// Gets the time between two tries to get the right to record refunds on an order
    /// </summary>
    protected virtual TimeSpan ClaimWaitStep => GoPayDefaults.ClaimWaitStep;

    #endregion
}

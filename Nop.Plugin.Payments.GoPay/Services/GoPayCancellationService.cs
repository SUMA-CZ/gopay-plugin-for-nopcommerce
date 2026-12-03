using Microsoft.AspNetCore.Http;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that cancels at GoPay the payments of a cancelled order that nobody has tried to pay,
/// so that they cannot be paid afterwards
/// </summary>
public class GoPayCancellationService
{
    #region Constants

    /// <summary>
    /// What stands in place of the state in the claim of the note about a payment that could not be cancelled
    /// </summary>
    private const string NOT_CANCELLED_NOTE = "not-cancelled";

    /// <summary>
    /// What stands in place of the state in the claim of the note about a paid payment whose order was cancelled as unpaid
    /// </summary>
    private const string PAID_NOTE = "paid-order-cancelled";

    #endregion

    #region Fields

    private readonly GoPayAlertService _alertService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayNoteService _noteService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly ILogger _logger;

    #endregion

    #region Ctor

    public GoPayCancellationService(GoPayAlertService alertService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayNoteService noteService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        ILogger logger)
    {
        _alertService = alertService;
        _goPayHttpClient = goPayHttpClient;
        _localeService = localeService;
        _noteService = noteService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _logger = logger;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Record that an order was cancelled as unpaid although a payment of it is paid, once: a note on the order and an alert.
    /// nopCommerce saves the whole order: whoever cancels it with a copy read before the payment arrived (its auto-cancel reads
    /// all the orders first and cancels them one by one) puts it back to unpaid, and no further signal comes from GoPay
    /// </summary>
    /// <param name="order">Cancelled order</param>
    /// <param name="payment">Payment record</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task RecordPaidAsync(Order order, GoPayPayment payment)
    {
        var sentence = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable", payment.StoreId);
        var goPayValues = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.Values.State", payment.StoreId, payment.State);

        await _noteService.WriteOnceAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, PAID_NOTE), payment, sentence, goPayValues,
            async _ => await _alertService.RaiseAsync(GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED, new GoPayAlertContext
            {
                Message = sentence,
                StoreId = payment.StoreId,
                Order = order,
                GoPayPaymentId = payment.GoPayPaymentId,
                GoPayDetails = goPayValues
            }));
    }

    #endregion

    #region Methods

    /// <summary>
    /// Cancel at GoPay every payment of a cancelled order that is still untouched (GoPay allows it only in the state CREATED),
    /// with the credentials of the account the payment was created with. A payment that is under way cannot be stopped;
    /// when GoPay refuses (the customer has just started to pay) the state is checked instead and a note says so.
    /// The merchant is alerted when an order that is cancelled as unpaid has a paid payment.
    /// An order of another payment method is not touched. This method never throws: the order is cancelled whatever GoPay says
    /// </summary>
    /// <param name="order">Cancelled order</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task CancelPaymentsAsync(Order order)
    {
        try
        {
            if (order is null || !string.Equals(order.PaymentMethodSystemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase))
                return;

            var payments = await _paymentRecordService.GetByOrderIdAsync(order.Id);
            if (order.PaymentStatus is PaymentStatus.Pending or PaymentStatus.Authorized)
            {
                foreach (var payment in payments.Where(payment => payment.State is GoPayDefaults.PaymentState.PAID or GoPayDefaults.PaymentState.PARTIALLY_REFUNDED))
                    await RecordPaidAsync(order, payment);
            }

            foreach (var payment in payments.Where(payment => payment.State == GoPayDefaults.PaymentState.CREATED))
            {
                string failure;
                var credentials = await _settingsProvider.GetCredentialsAsync(payment.StoreId, payment.IsProduction, payment.GoId);
                if (credentials is null)
                    failure = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Cancel.NoCredentials", payment.StoreId);
                else
                {
                    try
                    {
                        await _goPayHttpClient.CancelPaymentAsync(credentials, payment.GoPayPaymentId, order.Id);

                        var cancelled = await _paymentRecordService.GetByIdAsync(payment.Id) ?? payment;
                        cancelled.State = GoPayDefaults.PaymentState.CANCELED;
                        cancelled.LastCheckedOnUtc = DateTime.UtcNow;
                        await _paymentRecordService.UpdateAsync(cancelled);

                        //the note of the state "cancelled" of this payment: a later status check does not write another one
                        await _noteService.WriteOnceAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, GoPayDefaults.PaymentState.CANCELED), payment,
                            await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Cancel.Cancelled", payment.StoreId),
                            await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Sync.Values.State", payment.StoreId, GoPayDefaults.PaymentState.CANCELED));

                        continue;
                    }
                    catch (GoPayApiException exception)
                    {
                        //GoPay refuses a payment that is no longer untouched: its real state decides what happens next.
                        //Rejected credentials are dealt with by the status check as well (the merchant is alerted once)
                        if (exception.StatusCode == StatusCodes.Status409Conflict || exception.CredentialsRejected)
                            await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.ORDER_CANCELLED);

                        failure = await _localeService.GetMerchantTextAsync(exception.StatusCode == StatusCodes.Status409Conflict
                            ? "Plugins.Payments.GoPay.Cancel.Refused"
                            : "Plugins.Payments.GoPay.Cancel.Failed", payment.StoreId);
                        failure = $"{failure} {exception.GoPayDetails}";
                    }
                }

                var (_, note) = await _noteService.WriteOnceAsync(GoPayDefaults.GetNoteClaimKey(payment.GoPayPaymentId, NOT_CANCELLED_NOTE), payment,
                    await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Cancel.NotCancelled", payment.StoreId), failure);
                await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} {note} Order: {order.Id}.");
            }
        }
        catch (Exception exception)
        {
            try
            {
                await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} The GoPay payments of the cancelled order {order?.Id} could not be cancelled. {exception.Message}", exception);
            }
            catch
            {
                //nothing more can be done
            }
        }
    }

    #endregion
}

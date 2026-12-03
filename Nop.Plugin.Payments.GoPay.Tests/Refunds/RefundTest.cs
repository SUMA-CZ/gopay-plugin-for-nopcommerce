using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Plugin.Payments.GoPay.Tests.Sync;
using Nop.Services.Orders;
using Nop.Services.Payments;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Refunds;

/// <summary>
/// Base class of the refund tests: the status check of <see cref="SyncTest"/> with a GoPay that also takes refund requests
/// and lists the refunds of a payment
/// </summary>
public abstract class RefundTest : SyncTest
{
    protected const string REFUND_ID = "3050000001";
    protected const string SECOND_REFUND_ID = "3050000002";
    protected const string THIRD_REFUND_ID = "3050000003";
    protected const string UNABLE_TO_REFUND_NOTE = "Unable to refund order. Error 0: ";
    protected const string UNABLE_TO_PARTIALLY_REFUND_NOTE = "Unable to partially refund order. Error 0: ";

    private long _nextRefundId;

    /// <summary>
    /// Gets the refunds GoPay has, of every payment
    /// </summary>
    protected List<(string PaymentId, RefundDetails Refund)> GoPayRefunds { get; private set; }

    /// <summary>
    /// Gets the refund requests sent to GoPay, oldest first
    /// </summary>
    protected List<(GoPayCredentials Credentials, string PaymentId, long Amount, int? OrderId)> RefundRequests { get; private set; }

    /// <summary>
    /// Gets the payments whose refunds GoPay was asked for, oldest first
    /// </summary>
    protected List<string> RefundListRequests { get; private set; }

    /// <summary>
    /// Gets or sets what GoPay answers a refund request with instead of taking it
    /// </summary>
    protected Func<Exception> RefundRequestFailure { get; set; }

    /// <summary>
    /// Gets or sets what GoPay answers with instead of the list of refunds
    /// </summary>
    protected Func<Exception> RefundListFailure { get; set; }

    [SetUp]
    public void SetUpRefunds()
    {
        _nextRefundId = long.Parse(REFUND_ID);
        GoPayRefunds = new List<(string, RefundDetails)>();
        RefundRequests = new List<(GoPayCredentials, string, long, int?)>();
        RefundListRequests = new List<string>();
        RefundRequestFailure = null;
        RefundListFailure = null;
        FastRefundService.WaitTime = FastRefundService.DefaultWaitTime;

        Client.Setup(client => client.CreateRefundAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<int?>()))
            .Returns((GoPayCredentials credentials, string paymentId, long amount, int? orderId) =>
            {
                RefundRequests.Add((credentials, paymentId, amount, orderId));
                if (RefundRequestFailure is not null)
                    throw RefundRequestFailure();

                return Task.FromResult(GoPayHasRefund((_nextRefundId++).ToString(), amount, GoPayDefaults.RefundState.REQUESTED, paymentId));
            });

        Client.Setup(client => client.GetRefundsAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<int?>()))
            .Returns((GoPayCredentials _, string paymentId, int? _) =>
            {
                RefundListRequests.Add(paymentId);
                if (RefundListFailure is not null)
                    throw RefundListFailure();

                return Task.FromResult<IList<RefundDetails>>(GoPayRefunds.Where(item => item.PaymentId == paymentId)
                    .Select(item => new RefundDetails
                    {
                        Id = item.Refund.Id,
                        State = item.Refund.State,
                        Amount = item.Refund.Amount,
                        Currency = item.Refund.Currency,
                        CreatedAt = item.Refund.CreatedAt,
                        UpdatedAt = item.Refund.UpdatedAt
                    }).ToList());
            });

        UseFastRefundService(Context);
    }

    private static GoPayTestContext UseFastRefundService(GoPayTestContext context)
    {
        return context.Use<GoPayRefundService>(context.Create<FastRefundService>());
    }

    /// <summary>
    /// Build the status check of another request, with the short wait of the tests
    /// </summary>
    protected GoPaySynchronizer NewRefundRequest()
    {
        return UseFastRefundService(NewContext()).Create<FastSynchronizer>();
    }

    #region Orders

    /// <summary>
    /// Create an order paid by a GoPay payment, the way a customer's payment leaves it
    /// </summary>
    /// <param name="orderTotal">Order total in the primary store currency (USD)</param>
    /// <param name="currencyCode">Currency charged at GoPay</param>
    /// <param name="rate">Rate of the payment: units of the charged currency per unit of the order total</param>
    protected async Task<(Order Order, GoPayPayment Payment)> CreatePaidOrderAsync(decimal orderTotal = 100M, string currencyCode = "USD", decimal rate = 1M)
    {
        var order = await CreateOrderAsync(orderTotal);
        var payment = await CreatePaymentAsync(order);
        payment.CurrencyCode = currencyCode;
        payment.Rate = rate;
        payment.AmountInMinorUnits = (long)Math.Round(orderTotal * rate * 100);
        await Get<GoPayPaymentRecordService>().UpdateAsync(payment);

        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        Requests.Clear();
        RefundListRequests.Clear();
        EventRecorder.Reset();

        return (await ReloadOrderAsync(order.Id), await ReloadPaymentAsync());
    }

    /// <summary>
    /// What the merchant sees after a click on "Refund" or "Partial refund": a notice on the order page when GoPay accepted
    /// the request, otherwise an error
    /// </summary>
    protected record RefundClick(string Notice, string Error);

    /// <summary>
    /// Click a refund button of an order: nopCommerce's order processing service behind the plugin's proxy, as the shop has it
    /// </summary>
    private async Task<RefundClick> ClickAsync(Order order, Func<IOrderProcessingService, Order, Task<IList<string>>> click)
    {
        //a new service for each click: nopCommerce keeps the payment plugin it loaded once
        var orderProcessingService = GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context);
        var errors = await click(orderProcessingService, await ReloadOrderAsync(order.Id));
        var notices = Get<GoPayRefundNoticeService>().Take(order.Id);
        (errors.Count + notices.Count).Should().Be(1, "the merchant is told one thing");

        return new RefundClick(notices.SingleOrDefault(), errors.SingleOrDefault());
    }

    /// <summary>
    /// Click nopCommerce's "Refund" button of an order
    /// </summary>
    protected async Task<RefundClick> RefundAsync(Order order)
    {
        return await ClickAsync(order, (service, stored) => service.RefundAsync(stored));
    }

    /// <summary>
    /// Click nopCommerce's "Partial refund" button of an order
    /// </summary>
    protected async Task<RefundClick> PartiallyRefundAsync(Order order, decimal amount)
    {
        return await ClickAsync(order, (service, stored) => service.PartiallyRefundAsync(stored, amount));
    }

    /// <summary>
    /// Ask the payment method's refund for a refund, as nopCommerce's own refund does when the plugin's proxy is not in front of it
    /// </summary>
    protected async Task<string> RequestAsync(Order order, decimal? partialAmount = null)
    {
        var stored = await ReloadOrderAsync(order.Id);
        var result = await Get<GoPayRefundService>().RequestAsync(new RefundPaymentRequest
        {
            Order = stored,
            AmountToRefund = partialAmount ?? stored.OrderTotal,
            IsPartialRefund = partialAmount.HasValue
        });
        result.Success.Should().BeFalse("a refund is only requested: nopCommerce must not change the order yet");

        return result.Errors.Should().ContainSingle().Subject;
    }

    #endregion

    #region GoPay

    /// <summary>
    /// From now on GoPay has a refund of a payment
    /// </summary>
    protected RefundDetails GoPayHasRefund(string refundId, long amount, string state = GoPayDefaults.RefundState.SUCCESS, string paymentId = PAYMENT_ID,
        string currency = "USD")
    {
        var refund = new RefundDetails { Id = refundId, State = state, Amount = amount, Currency = currency, CreatedAt = DateTime.UtcNow.AddSeconds(GoPayRefunds.Count) };
        GoPayRefunds.Add((paymentId, refund));

        return refund;
    }

    /// <summary>
    /// From now on GoPay reports a refund in another state
    /// </summary>
    protected void GoPayMovesRefund(string refundId, string state)
    {
        var refund = GoPayRefunds.Single(item => item.Refund.Id == refundId).Refund;
        refund.State = state;
        refund.UpdatedAt = DateTime.UtcNow;
    }

    /// <summary>
    /// From now on GoPay reports the payment in the state its settled refunds give, as the answer to the status request
    /// </summary>
    protected async Task GoPayAnswersWithRefundStateAsync(string goPayPaymentId = PAYMENT_ID)
    {
        var payment = await ReloadPaymentAsync(goPayPaymentId);
        var refunded = GoPayRefunds.Where(item => item.PaymentId == goPayPaymentId && item.Refund.State == GoPayDefaults.RefundState.SUCCESS).Sum(item => item.Refund.Amount);
        GoPayAnswers(payment, refunded <= 0
            ? GoPayDefaults.PaymentState.PAID
            : refunded >= payment.AmountInMinorUnits ? GoPayDefaults.PaymentState.REFUNDED : GoPayDefaults.PaymentState.PARTIALLY_REFUNDED);
    }

    /// <summary>
    /// GoPay settles a refund and the signal about it reaches the shop
    /// </summary>
    protected async Task<GoPaySyncResult> SettleAsync(string refundId = REFUND_ID, string state = GoPayDefaults.RefundState.SUCCESS,
        string source = GoPayDefaults.SignalSource.EVENT_LOG)
    {
        GoPayMovesRefund(refundId, state);
        await GoPayAnswersWithRefundStateAsync();

        return await SyncAsync(source: source);
    }

    #endregion

    #region What happened

    /// <summary>
    /// Get the record of a refund as it is stored
    /// </summary>
    protected async Task<GoPayRefund> ReloadRefundAsync(string refundId = REFUND_ID)
    {
        return await Get<GoPayRefundRecordService>().GetByGoPayRefundIdAsync(refundId);
    }

    /// <summary>
    /// Get GoPay's own values of a refund as the plugin writes them into a note
    /// </summary>
    protected static string RefundValues(string refundId, string state, long amount, string currency = "USD")
    {
        return string.Format(Texts["Plugins.Payments.GoPay.Refund.Values"], refundId, state, amount, currency);
    }

    /// <summary>
    /// Get the notes of the plugin about settled and failed refunds of a payment, oldest first
    /// </summary>
    protected static async Task<IList<string>> GetRefundNotesAsync(int orderId, string goPayPaymentId = PAYMENT_ID)
    {
        return (await GetPaymentNotesAsync(orderId, goPayPaymentId))
            .Where(note => note.Contains("GoPay: refund ") && !note.Contains($", state {GoPayDefaults.RefundState.REQUESTED},")).ToList();
    }

    /// <summary>
    /// Get the notes of the plugin about refund requests GoPay accepted, oldest first
    /// </summary>
    protected static async Task<IList<string>> GetRefundRequestNotesAsync(int orderId, string goPayPaymentId = PAYMENT_ID)
    {
        return (await GetPaymentNotesAsync(orderId, goPayPaymentId))
            .Where(note => note.Contains("GoPay: refund ") && note.Contains($", state {GoPayDefaults.RefundState.REQUESTED},")).ToList();
    }

    #endregion
}

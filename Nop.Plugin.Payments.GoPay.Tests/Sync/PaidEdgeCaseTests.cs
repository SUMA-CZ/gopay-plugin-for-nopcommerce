using AwesomeAssertions;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// A paid payment whose order cannot simply be marked as paid: the order was cancelled or deleted meanwhile,
/// another payment of the order was paid before, or the merchant marked the order as paid by hand.
/// Nothing changes on the order; a note says what was found and the merchant is alerted when money has to be dealt with
/// </summary>
[TestFixture]
public class PaidEdgeCaseTests : SyncTest
{
    /// <summary>
    /// Every payment was dealt with once. The claim of the order is used up only when the order was marked:
    /// an order that was not marked can be, by another payment of it
    /// </summary>
    private async Task AssertPaidClaimsCompletedAsync(Order order, bool orderMarked, params string[] goPayPaymentIds)
    {
        var claims = await Claims.Table.Where(claim => claim.OrderId == order.Id).ToListAsync();
        var claimKeys = goPayPaymentIds.Select(goPayPaymentId => GoPayDefaults.GetNoteClaimKey(goPayPaymentId, GoPayDefaults.PaymentState.PAID));
        claims.Select(claim => claim.ClaimKey).Should().BeEquivalentTo(orderMarked ? claimKeys.Append(GoPayDefaults.GetPaidClaimKey(order.Id)) : claimKeys);
        claims.Should().OnlyContain(claim => claim.CompletedOnUtc != null);
    }

    /// <summary>
    /// The merchant puts a cancelled order back (nopCommerce changes nothing but the status then)
    /// </summary>
    private async Task RestoreOrderAsync(Order order)
    {
        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus = OrderStatus.Pending;
        await GetService<IOrderService>().UpdateOrderAsync(stored);
    }

    #region Cancelled or deleted order

    [Test]
    public async Task PaidForACancelledOrderIsNotedAndAlertedAndTheOrderStaysCancelled()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        EventRecorder.Reset();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID, "BANK_ACCOUNT");

        var result = await SyncAsync();
        var repeated = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        result.MarkedAsPaid.Should().BeFalse();
        result.Changed.Should().BeTrue();
        result.Order.OrderStatus.Should().Be(OrderStatus.Cancelled);
        repeated.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        repeated.Changed.Should().BeFalse();

        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus.Should().Be(OrderStatus.Cancelled);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.PaidDateUtc.Should().BeNull();
        stored.CaptureTransactionId.Should().BeNullOrEmpty();
        EventRecorder.PaidOrderIds.Should().BeEmpty();
        EventRecorder.StatusChanges.Should().BeEmpty();
        (await GetOrderNotesAsync(order.Id)).Should().NotContain(MARKED_AS_PAID_NOTE);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.PAID, "the state of the payment is recorded all the same");

        const string goPayValues = "state PAID, payment method BANK_ACCOUNT";
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable", goPayValues));
        Alerts.Should().ContainSingle("the alert is raised once, not with every signal");
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
        Alerts[0].Context.Message.Should().Be(Texts["Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable"]);
        Alerts[0].Context.Order.Id.Should().Be(order.Id);
        Alerts[0].Context.StoreId.Should().Be(order.StoreId);
        Alerts[0].Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
        Alerts[0].Context.GoPayDetails.Should().Be(goPayValues);
        await AssertPaidClaimsCompletedAsync(order, false, PAYMENT_ID);
    }

    [Test]
    public async Task PaymentOfARestoredOrderMarksItWhenTheEarlierOneWasRefunded()
    {
        //paid after the order was cancelled; the merchant refunds that payment in the GoPay account and restores the order
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.REFUNDED);
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);
        await RestoreOrderAsync(order);
        Alerts.Clear();
        EventRecorder.Reset();

        //the customer pays the order again
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID);
        var result = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);

        result.MarkedAsPaid.Should().BeTrue();
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Paid);
        stored.CaptureTransactionId.Should().Be(SECOND_PAYMENT_ID);
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await GetPaymentNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"));
        Alerts.Should().BeEmpty("the money arrived once");
    }

    [Test]
    public async Task PaymentOfARestoredOrderIsASecondOneWhileTheMoneyOfTheEarlierOneIsThere()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync();
        await RestoreOrderAsync(order);
        Alerts.Clear();

        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID);
        var result = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);

        result.MarkedAsPaid.Should().BeFalse();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await GetPaymentNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(
            Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment", "state PAID", PAYMENT_ID));
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.SECOND_PAYMENT);
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    public async Task RestoredOrderIsNotMarkedByARepeatedSignalOfThePaymentItWasCancelledWith(string state)
    {
        //the note tells the merchant to mark a restored order by hand; a payment refunded meanwhile must not mark it
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync();
        await RestoreOrderAsync(order);
        EventRecorder.Reset();

        GoPayAnswers(payment, state);
        var result = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.MarkedAsPaid.Should().BeFalse();
        result.Order.OrderStatus.Should().Be(OrderStatus.Pending, "the result carries the order as it is now");
        await AssertUnpaidAndPayableAsync(order);
        Alerts.Should().ContainSingle();
    }

    [Test]
    public async Task OrderIsReadFromTheDatabaseNotFromTheCacheOfTheRequest()
    {
        //the request has loaded the order before (nopCommerce keeps it for the whole request);
        //meanwhile another request or application instance cancels the order
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var orderService = GetService<IOrderService>();
        (await orderService.GetOrderByIdAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Pending);

        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus = OrderStatus.Cancelled;
        await GetService<IRepository<Order>>().UpdateAsync(stored, false);
        (await orderService.GetOrderByIdAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Pending, "the copy kept for the request is out of date");
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        try
        {
            var result = await SyncAsync();

            result.MarkedAsPaid.Should().BeFalse();
            result.Order.OrderStatus.Should().Be(OrderStatus.Cancelled);
            (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
            EventRecorder.PaidOrderIds.Should().BeEmpty();
            Alerts.Should().ContainSingle(alert => alert.Code == GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
        }
        finally
        {
            //the cache of the "request" lives as long as the test run: an update through nopCommerce clears the order from it
            await orderService.UpdateOrderAsync(await ReloadOrderAsync(order.Id));
        }
    }

    [Test]
    public async Task PaidForADeletedOrderIsNotedAndAlerted()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await GetService<IOrderService>().DeleteOrderAsync(await ReloadOrderAsync(order.Id));
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.MarkedAsPaid.Should().BeFalse();
        var stored = await ReloadOrderAsync(order.Id);
        stored.Deleted.Should().BeTrue();
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        EventRecorder.PaidOrderIds.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable", "state PAID"));
        Alerts.Should().ContainSingle(alert => alert.Code == GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
    }

    [Test]
    public async Task TwoPaymentsPaidForACancelledOrderAreBothAlerted()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID);

        await SyncAsync();
        await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);
        await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        Alerts.Select(alert => (alert.Code, alert.Context.GoPayPaymentId)).Should().Equal(
            (GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED, PAYMENT_ID),
            (GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED, SECOND_PAYMENT_ID));
        await AssertPaidClaimsCompletedAsync(order, false, PAYMENT_ID, SECOND_PAYMENT_ID);
    }

    [TestCase(PaymentStatus.Refunded)]
    [TestCase(PaymentStatus.Voided)]
    public async Task PaidForAnOrderThatCanNoLongerBeMarkedIsNotedAndAlerted(PaymentStatus paymentStatus)
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus = paymentStatus;
        await GetService<IOrderService>().UpdateOrderAsync(stored);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.MarkedAsPaid.Should().BeFalse();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(paymentStatus);
        EventRecorder.PaidOrderIds.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable", "state PAID"));
        Alerts.Should().ContainSingle(alert => alert.Code == GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
    }

    [Test]
    public async Task LaterSignalForAnOrderCancelledAfterItWasPaidChangesNothing()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);

        var result = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.Changed.Should().BeFalse("the order carries this payment: the signal is a repeat, not money for a cancelled order");
        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus.Should().Be(OrderStatus.Cancelled);
        stored.PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"));
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task LaterSignalForAnOrderRefundedByHandAfterItWasPaidChangesNothing()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        await OrderProcessingService.RefundOfflineAsync(await ReloadOrderAsync(order.Id));

        var result = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.Changed.Should().BeFalse();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Refunded);
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        Alerts.Should().BeEmpty();
    }

    #endregion

    #region Second payment

    [Test]
    public async Task SecondPaidPaymentOfAnOrderIsNotedAndAlertedAndChangesNothing()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID, "PAYMENT_CARD");
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        var paidDateUtc = (await ReloadOrderAsync(order.Id)).PaidDateUtc;

        //the old bank transfer of the first attempt completes after the order was paid by card
        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID, "BANK_ACCOUNT");
        var result = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);
        var repeated = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        result.MarkedAsPaid.Should().BeFalse();
        result.Changed.Should().BeTrue();
        repeated.Changed.Should().BeFalse();

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Paid);
        stored.CaptureTransactionId.Should().Be(PAYMENT_ID, "the transaction field keeps the payment the order was paid by");
        stored.PaidDateUtc.Should().Be(paidDateUtc);
        (await GetOrderNotesAsync(order.Id)).Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1);
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await CountOrderPaidEmailsAsync(order)).Should().Be(2);
        (await ReloadPaymentAsync(SECOND_PAYMENT_ID)).State.Should().Be(GoPayDefaults.PaymentState.PAID);

        const string goPayValues = "state PAID, payment method BANK_ACCOUNT";
        (await GetPaymentNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(
            Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment", goPayValues, PAYMENT_ID));
        Alerts.Should().ContainSingle();
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.SECOND_PAYMENT);
        Alerts[0].Context.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment"], PAYMENT_ID));
        Alerts[0].Context.Order.Id.Should().Be(order.Id);
        Alerts[0].Context.GoPayPaymentId.Should().Be(SECOND_PAYMENT_ID);
        Alerts[0].Context.GoPayDetails.Should().Be(goPayValues);
        await AssertPaidClaimsCompletedAsync(order, true, PAYMENT_ID, SECOND_PAYMENT_ID);
    }

    [Test]
    public async Task PaymentsOfDifferentOrdersDoNotAffectEachOther()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var (otherOrder, otherPayment) = await CreateOrderWithPaymentAsync(SECOND_PAYMENT_ID);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        GoPayAnswers(otherPayment, GoPayDefaults.PaymentState.PAID);

        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        (await SyncAsync(SECOND_PAYMENT_ID)).MarkedAsPaid.Should().BeTrue();

        (await ReloadOrderAsync(order.Id)).CaptureTransactionId.Should().Be(PAYMENT_ID);
        (await ReloadOrderAsync(otherOrder.Id)).CaptureTransactionId.Should().Be(SECOND_PAYMENT_ID);
        EventRecorder.PaidOrderIds.Should().BeEquivalentTo(new[] { order.Id, otherOrder.Id });
        Alerts.Should().BeEmpty();
    }

    #endregion

    #region Other amount

    [Test]
    public async Task PaymentOfAnOrderWhoseTotalWasChangedMarksItAndAlertsTheMerchant()
    {
        //the merchant added a product after the payment had been created
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderTotal = 150M;
        await GetService<IOrderService>().UpdateOrderAsync(stored);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.MarkedAsPaid.Should().BeTrue();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.OtherAmount", "state PAID", "100.00 USD", "150.00 USD"));
        Alerts.Should().ContainSingle();
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.PAYMENT_MISMATCH);
        Alerts[0].Context.Order.Id.Should().Be(order.Id);
        Alerts[0].Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
    }

    #endregion

    #region Paid by hand

    [Test]
    public async Task PaidForAnOrderMarkedByHandIsOnlyNoted()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.MarkOrderAsPaidAsync(await ReloadOrderAsync(order.Id));
        var paidDateUtc = (await ReloadOrderAsync(order.Id)).PaidDateUtc;
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();
        var repeated = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.MarkedAsPaid.Should().BeFalse();
        result.Changed.Should().BeTrue();
        repeated.Changed.Should().BeFalse();

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Paid);
        stored.PaidDateUtc.Should().Be(paidDateUtc);
        stored.CaptureTransactionId.Should().BeNullOrEmpty("the order was not paid by this payment");
        (await GetOrderNotesAsync(order.Id)).Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1, "only the merchant's own marking");
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.AlreadyPaid", "state PAID"));
        Alerts.Should().BeEmpty("a note, not an alert");
        await AssertPaidClaimsCompletedAsync(order, false, PAYMENT_ID);
    }

    [Test]
    public async Task PaidForAnOrderPaidByHandAndPartlyRefundedDoesNotMarkItAgain()
    {
        //nopCommerce itself would let a partly refunded order be marked as paid once more
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.MarkOrderAsPaidAsync(await ReloadOrderAsync(order.Id));
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus = PaymentStatus.PartiallyRefunded;
        stored.RefundedAmount = 10;
        await GetService<IOrderService>().UpdateOrderAsync(stored);
        OrderProcessingService.CanMarkOrderAsPaid(stored).Should().BeTrue();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.MarkedAsPaid.Should().BeFalse();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.PartiallyRefunded);
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.AlreadyPaid", "state PAID"));
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task SecondGoPayPaymentForAnOrderMarkedByHandIsAlerted()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        await OrderProcessingService.MarkOrderAsPaidAsync(await ReloadOrderAsync(order.Id));
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID);

        await SyncAsync();
        await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.AlreadyPaid", "state PAID"));
        (await GetPaymentNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(
            Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment", "state PAID", PAYMENT_ID));
        Alerts.Select(alert => (alert.Code, alert.Context.GoPayPaymentId)).Should().Equal((GoPayDefaults.AlertCode.SECOND_PAYMENT, SECOND_PAYMENT_ID));
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await ReloadOrderAsync(order.Id)).CaptureTransactionId.Should().BeNullOrEmpty();
    }

    #endregion
}

using System.Collections.Concurrent;
using AwesomeAssertions;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Plugin.Payments.GoPay.Tests.Sync;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Refunds;

/// <summary>
/// What the status check does with the refunds GoPay reports: a settled refund is recorded on the order once,
/// a failed one leaves the order as it was, and a refund issued in the GoPay account ends the same way as one requested in the shop
/// </summary>
[TestFixture]
public class RefundSyncTests : RefundTest
{
    private const string MARKED_AS_REFUNDED_NOTE = "Order has been marked as refunded. Amount = ";
    private const string MARKED_AS_PARTIALLY_REFUNDED_NOTE = "Order has been marked as partially refunded. Amount = ";

    private static string RefundNote(string resourceName, string refundId, string state, long amount, string currency, params object[] arguments)
    {
        return Note(PAYMENT_ID, $"Plugins.Payments.GoPay.Refund.Note.{resourceName}", RefundValues(refundId, state, amount, currency),
            new object[] { refundId }.Concat(arguments).ToArray());
    }

    private async Task AssertRefundedAsync(Order order, PaymentStatus paymentStatus, decimal refundedAmount, params decimal[] refunds)
    {
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(paymentStatus);
        stored.RefundedAmount.Should().Be(refundedAmount);
        EventRecorder.Refunds.Should().Equal(refunds.Select(amount => (order.Id, amount)), "one OrderRefundedEvent per refund");
        (await GetOrderNotesAsync(order.Id)).Count(note => note.StartsWith(MARKED_AS_REFUNDED_NOTE) || note.StartsWith(MARKED_AS_PARTIALLY_REFUNDED_NOTE))
            .Should().Be(refunds.Length, "nopCommerce recorded each refund once");
    }

    #region Settled

    [Test]
    public async Task SettledFullRefundMarksTheOrderAsRefundedOnce()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);

        var result = await SettleAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.REFUNDED);
        result.Changed.Should().BeTrue();
        result.Order.PaymentStatus.Should().Be(PaymentStatus.Refunded);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
        (await GetOrderNotesAsync(order.Id)).Should().Contain($"{MARKED_AS_REFUNDED_NOTE}{order.OrderTotal}");
        (await GetRefundNotesAsync(order.Id)).Should().Equal(
            RefundNote("Settled", REFUND_ID, "SUCCESS", 10000, "USD", "100.00 USD", "100.00 USD"));

        var refund = await ReloadRefundAsync();
        refund.State.Should().Be(GoPayDefaults.RefundState.SUCCESS);
        refund.BookedOnUtc.Should().NotBeNull();
        refund.OrderAmount.Should().Be(100);
        (await Claims.Table.Where(claim => claim.ClaimKey == GoPayDefaults.GetRefundBookingClaimKey(order.Id)).ToListAsync()).Should().BeEmpty(
            "the right to record refunds on the order is given back");
        (await Claims.Table.SingleAsync(claim => claim.ClaimKey == GoPayDefaults.GetRefundClaimKey(REFUND_ID))).CompletedOnUtc.Should().NotBeNull();
        Alerts.Should().BeEmpty();
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.REFUNDED);
    }

    [Test]
    public async Task SettledRefundSeenAgainChangesNothing()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        await SettleAsync();

        var again = await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);
        var andAgain = await NewRefundRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);

        again.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        again.Changed.Should().BeFalse();
        andAgain.Changed.Should().BeFalse();
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
        (await GetRefundNotesAsync(order.Id)).Should().ContainSingle();
    }

    [Test]
    public async Task SettledPartsAddUpToTheOrderTotal()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await PartiallyRefundAsync(order, 30M);

        var first = await SettleAsync();

        first.State.Should().Be(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED);
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 30, 30);
        (await GetOrderNotesAsync(order.Id)).Should().Contain($"{MARKED_AS_PARTIALLY_REFUNDED_NOTE}30");

        await PartiallyRefundAsync(order, 45.5M);
        await SettleAsync(SECOND_REFUND_ID);
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 75.5M, 30, 45.5M);

        await PartiallyRefundAsync(order, 24.5M);
        var last = await SettleAsync(THIRD_REFUND_ID);

        last.State.Should().Be(GoPayDefaults.PaymentState.REFUNDED);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 30, 45.5M, 24.5M);
        RefundRequests.Select(request => request.Amount).Should().Equal(3000, 4550, 2450);
        (await GetRefundNotesAsync(order.Id)).Should().HaveCount(3);
    }

    [Test]
    public async Task TwoRefundsSettledBeforeOneSignalAreBothRecorded()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await PartiallyRefundAsync(order, 30M);
        await PartiallyRefundAsync(order, 20M);
        GoPayMovesRefund(REFUND_ID, GoPayDefaults.RefundState.SUCCESS);

        await SettleAsync(SECOND_REFUND_ID);

        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 50, 30, 20);
    }

    [Test]
    public async Task RequestedRefundIsLeftWaiting()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        RefundListRequests.Should().Equal(new[] { PAYMENT_ID }, "the shop waits for a refund, so every signal asks for the refunds");
        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);
        (await ReloadRefundAsync()).State.Should().Be(GoPayDefaults.RefundState.REQUESTED);
        (await GetRefundNotesAsync(order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task ReturnAndNotificationOfAPaymentThatWasJustPaidDoNotAskForRefunds()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);
        await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);
        RefundListRequests.Should().BeEmpty();

        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);
        RefundListRequests.Should().Equal(PAYMENT_ID);
        await AssertPaidExactlyOnceAsync(order);
    }

    #endregion

    #region Another currency

    [Test]
    public async Task RefundsOfAPaymentInAnotherCurrencyLeaveNoResidueOnTheOrder()
    {
        //10 USD charged as 3.33 EUR and refunded at GoPay as 1.67 EUR and 1.66 EUR
        var (order, _) = await CreatePaidOrderAsync(10M, "EUR", 0.3333M);
        GoPayHasRefund(REFUND_ID, 167, currency: "EUR");
        await GoPayAnswersWithRefundStateAsync();

        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        //1.67 EUR / 0.3333 = 5.0105 USD
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 5.01M, 5.01M);

        GoPayHasRefund(SECOND_REFUND_ID, 166, currency: "EUR");
        await GoPayAnswersWithRefundStateAsync();
        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        //the refund that completes the payment takes what is left of the order: 4.99 USD, not 1.66 / 0.3333 = 4.98
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 10, 5.01M, 4.99M);
        (await GetRefundNotesAsync(order.Id)).Should().Equal(
            RefundNote("SettledAtGoPay", REFUND_ID, "SUCCESS", 167, "EUR", "1.67 EUR", "5.01 USD"),
            RefundNote("SettledAtGoPay", SECOND_REFUND_ID, "SUCCESS", 166, "EUR", "1.66 EUR", "4.99 USD"));
    }

    [Test]
    public async Task RequestedPartOfAPaymentInAnotherCurrencyIsRecordedWithTheAmountTheMerchantAskedFor()
    {
        var (order, _) = await CreatePaidOrderAsync(100M, "EUR", 0.3333M);
        await PartiallyRefundAsync(order, 5M);

        await SettleAsync();

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(167);
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 5, 5);
    }

    #endregion

    #region Issued in the GoPay account

    private async Task<Order> ChangeTotalAsync(Order order, decimal orderTotal)
    {
        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderTotal = orderTotal;
        await GetService<IOrderService>().UpdateOrderAsync(stored);

        return stored;
    }

    [Test]
    public async Task RefundOfThePaymentOfAnOrderWhoseTotalWasRaisedIsRecordedWithWhatWasReturned()
    {
        //goods for 50 USD were added and paid another way; the payment of 100 USD is refunded in full
        var (order, _) = await CreatePaidOrderAsync();
        await ChangeTotalAsync(order, 150M);

        await PartiallyRefundAsync(order, 100M);
        await SettleAsync();

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(10000);
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 100, 100);
    }

    [Test]
    public async Task RefundButtonOfAnOrderWhoseTotalWasRaisedRecordsWhatGoPayCanReturn()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await ChangeTotalAsync(order, 150M);

        await RefundAsync(order);
        await SettleAsync();

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(10000);
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 100, 100);
    }

    [Test]
    public async Task RefundIssuedInTheGoPayAccountForAnOrderWhoseTotalWasRaisedIsRecordedWithWhatWasReturned()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await ChangeTotalAsync(order, 150M);
        GoPayHasRefund(REFUND_ID, 10000);
        await GoPayAnswersWithRefundStateAsync();

        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 100, 100);
    }

    [Test]
    public async Task PartOfAnOrderWhoseTotalWasLoweredReturnsOnlyThatPart()
    {
        //goods for 60 USD were taken off the paid order; what is left of the order is less than what is left of the payment
        var (order, _) = await CreatePaidOrderAsync();
        await ChangeTotalAsync(order, 40M);

        await PartiallyRefundAsync(order, 40M);

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(4000);
    }

    [Test]
    public async Task RefundIssuedInTheGoPayAccountEndsOnTheOrderLikeOneFromTheShop()
    {
        var (order, payment) = await CreatePaidOrderAsync();
        GoPayHasRefund("3059999999", 2500);
        await GoPayAnswersWithRefundStateAsync();

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        result.Changed.Should().BeTrue();
        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 25, 25);
        (await GetRefundNotesAsync(order.Id)).Should().Equal(
            RefundNote("SettledAtGoPay", "3059999999", "SUCCESS", 2500, "USD", "25.00 USD", "25.00 USD"));
        var refund = await ReloadRefundAsync("3059999999");
        refund.Origin.Should().Be(GoPayRefundOrigin.GoPayAccount);
        refund.PaymentRecordId.Should().Be(payment.Id);
        refund.OrderAmount.Should().Be(25);
        refund.BookedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task FullRefundIssuedInTheGoPayAccountMarksTheOrderAsRefunded()
    {
        var (order, _) = await CreatePaidOrderAsync();
        GoPayHasRefund("3059999999", 10000);
        await GoPayAnswersWithRefundStateAsync();

        await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);

        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
    }

    [Test]
    public async Task OrderThatMissedThePaymentIsMarkedAsPaidBeforeItsRefundIsRecorded()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayHasRefund("3059999999", 4000);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PARTIALLY_REFUNDED);

        var result = await SyncAsync();

        result.MarkedAsPaid.Should().BeTrue();
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.PartiallyRefunded);
        stored.RefundedAmount.Should().Be(40);
        stored.CaptureTransactionId.Should().Be(PAYMENT_ID);
        (await GetOrderNotesAsync(order.Id)).Should().ContainInOrder(MARKED_AS_PAID_NOTE, $"{MARKED_AS_PARTIALLY_REFUNDED_NOTE}40");
    }

    [Test]
    public async Task RefundOfASecondPaymentIsNotRecordedOnTheOrder()
    {
        var (order, _) = await CreatePaidOrderAsync();
        var second = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(second, GoPayDefaults.PaymentState.PAID);
        await SyncAsync(SECOND_PAYMENT_ID);
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.SECOND_PAYMENT);
        EventRecorder.Reset();

        //the merchant refunds the payment that is one too many in the GoPay account
        GoPayHasRefund("3059999999", 10000, paymentId: SECOND_PAYMENT_ID);
        GoPayAnswers(second, GoPayDefaults.PaymentState.REFUNDED);
        var result = await SyncAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);
        (await GetRefundNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(
            Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Refund.Note.NotOnOrder", RefundValues("3059999999", "SUCCESS", 10000), "3059999999", "100.00 USD"));
        (await ReloadRefundAsync("3059999999")).BookedOnUtc.Should().NotBeNull("the refund is dealt with and is not looked at again");
    }

    [Test]
    public async Task RefundOfAnOrderAlreadyRefundedByHandIsNotAddedAgain()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await OrderProcessingService.RefundOfflineAsync(await ReloadOrderAsync(order.Id));
        EventRecorder.Reset();
        GoPayHasRefund("3059999999", 10000);
        await GoPayAnswersWithRefundStateAsync();

        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Refunded);
        stored.RefundedAmount.Should().Be(100);
        EventRecorder.Refunds.Should().BeEmpty();
        (await GetRefundNotesAsync(order.Id)).Should().Equal(
            RefundNote("NothingLeft", "3059999999", "SUCCESS", 10000, "USD", "100.00 USD"));
    }

    #endregion

    #region Failed

    [Test]
    public async Task FailedRefundLeavesTheOrderWritesOneNoteAndAlertsOnce()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await PartiallyRefundAsync(order, 30M);

        var result = await SettleAsync(REFUND_ID, GoPayDefaults.RefundState.FAILED);
        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);
        await NewRefundRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID, "a failed refund leaves the state of the payment untouched");
        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);
        var note = RefundNote("Failed", REFUND_ID, "FAILED", 3000, "USD", "30.00 USD");
        (await GetRefundNotesAsync(order.Id)).Should().Equal(note);

        var alert = Alerts.Should().ContainSingle().Subject;
        alert.Code.Should().Be(GoPayDefaults.AlertCode.REFUND_FAILED);
        alert.Context.Order.Id.Should().Be(order.Id);
        alert.Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
        alert.Context.GoPayDetails.Should().Be(RefundValues(REFUND_ID, "FAILED", 3000));
        alert.Context.Message.Should().Contain(REFUND_ID).And.Contain("Request the refund again");

        var refund = await ReloadRefundAsync();
        refund.State.Should().Be(GoPayDefaults.RefundState.FAILED);
        refund.BookedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task RefundCanBeRequestedAgainAfterAFailure()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        await SettleAsync(REFUND_ID, GoPayDefaults.RefundState.FAILED);

        await RefundAsync(order);
        await SettleAsync(SECOND_REFUND_ID);

        RefundRequests.Select(request => request.Amount).Should().Equal(10000, 10000);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
    }

    [Test]
    public async Task FailedRefundIssuedInTheGoPayAccountIsNotedAsWell()
    {
        var (order, _) = await CreatePaidOrderAsync();
        GoPayHasRefund("3059999999", 2500, GoPayDefaults.RefundState.FAILED);

        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);
        (await GetRefundNotesAsync(order.Id)).Should().ContainSingle();
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.REFUND_FAILED);
    }

    #endregion

    #region Together, and after a request that died

    [Test]
    public async Task SettledRefundWaitsWhileAnotherRequestRecordsRefundsOnTheOrder()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        var otherClaim = new GoPayClaim { ClaimKey = GoPayDefaults.GetRefundBookingClaimKey(order.Id), OrderId = order.Id, CreatedOnUtc = DateTime.UtcNow };
        await Claims.InsertAsync(otherClaim);

        var result = await SettleAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
        result.IsPermanentFailure.Should().BeFalse();
        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);
        LogEntries.Should().Contain(entry => entry.Level == "Warning" && entry.Message.Contains(PAYMENT_ID));

        //the other request is done
        await Get<GoPayClaimService>().ReleaseAsync(otherClaim);
        (await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG)).Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
    }

    [Test]
    public async Task RightLeftByARequestThatDiedIsTakenOverAfterTheStaleAge()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        await Claims.InsertAsync(new GoPayClaim
        {
            ClaimKey = GoPayDefaults.GetRefundBookingClaimKey(order.Id),
            OrderId = order.Id,
            CreatedOnUtc = DateTime.UtcNow - GoPayDefaults.StaleClaimAge - TimeSpan.FromSeconds(5)
        });

        var result = await SettleAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
    }

    [Test]
    public async Task RequestThatDiedAfterNopCommerceSavedTheRefundDoesNotMakeItCountTwice()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await PartiallyRefundAsync(order, 30M);

        //the request recorded what the order had, nopCommerce saved the refund, and the process stopped before the record was closed
        var refund = await ReloadRefundAsync();
        refund.OrderRefundedAmountBefore = 0;
        await Get<GoPayRefundRecordService>().UpdateAsync(refund);
        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 30M);

        await SettleAsync();
        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        await AssertRefundedAsync(order, PaymentStatus.PartiallyRefunded, 30, 30);
        (await ReloadRefundAsync()).BookedOnUtc.Should().NotBeNull();
        (await GetRefundNotesAsync(order.Id)).Should().Equal(
            RefundNote("Settled", REFUND_ID, "SUCCESS", 3000, "USD", "30.00 USD", "30.00 USD"));
    }

    [Test]
    public void ManyRequestsThatTakeTurnsRecordASettledRefundOnce()
    {
        const int requests = 8;
        var results = new ConcurrentBag<GoPaySyncResult>();
        Order order = null;

        SingleThread.Run(async () =>
        {
            (order, var payment) = await CreatePaidOrderAsync();
            await RefundAsync(order);
            GoPayMovesRefund(REFUND_ID, GoPayDefaults.RefundState.SUCCESS);
            var details = Details(payment, GoPayDefaults.PaymentState.REFUNDED);
            GoPayAnswers(PAYMENT_ID, async () =>
            {
                await Task.Yield();
                return details;
            });
            FastRefundService.WaitTime = TimeSpan.FromSeconds(30);

            GoPaySynchronizer newTurnTakingRequest()
            {
                var context = NewContext();
                var claimService = context.Create<InterleavedClaimService>();
                claimService.BeforeTryClaim = async _ => await Task.Yield();
                claimService.AfterTryClaim = async (_, _) => await Task.Yield();
                claimService.BeforeComplete = async _ => await Task.Yield();
                context.Use<GoPayClaimService>(claimService);
                context.Use<GoPayRefundService>(context.Create<FastRefundService>());

                return context.Create<FastSynchronizer>();
            }

            await Task.WhenAll(Enumerable.Range(0, requests).Select(async _ =>
                results.Add(await newTurnTakingRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG))));

            await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
            (await GetRefundNotesAsync(order.Id)).Should().ContainSingle();
        });

        results.Should().HaveCount(requests);
        results.Should().OnlyContain(result => result.Outcome == GoPaySyncOutcome.Synchronized);
        results.Count(result => result.Changed).Should().BeInRange(1, 2, "one request stores the new state of the payment and one records the refund");
    }

    #endregion

    #region GoPay does not answer

    [Test]
    public async Task RefundsThatCannotBeReadLeaveTheOrderForTheNextSignal()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        RefundListFailure = () => new GoPayApiException("GoPay did not answer GET /payments/300000001/refunds within 10 seconds");

        var result = await SettleAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.NoAnswer);
        await AssertRefundedAsync(order, PaymentStatus.Paid, 0);

        RefundListFailure = null;
        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);
        await AssertRefundedAsync(order, PaymentStatus.Refunded, 100, 100);
    }

    #endregion
}

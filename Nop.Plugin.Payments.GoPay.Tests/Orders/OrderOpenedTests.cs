using AwesomeAssertions;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Refunds;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Orders;

/// <summary>
/// The status check made when an order is opened (ORD-8): only while there is something to wait for,
/// at most once a minute per payment, and never in a loop
/// </summary>
[TestFixture]
public class OrderOpenedTests : RefundTest
{
    private async Task<bool> OpenAsync(int orderId)
    {
        return await Get<GoPayOrderOpenedService>().CheckAsync(await ReloadOrderAsync(orderId));
    }

    private async Task AMinuteLaterAsync(string goPayPaymentId = PAYMENT_ID)
    {
        var payment = await ReloadPaymentAsync(goPayPaymentId);
        payment.LastCheckedOnUtc = DateTime.UtcNow - GoPayDefaults.OrderOpenedCheckInterval - TimeSpan.FromSeconds(1);
        await Get<GoPayPaymentRecordService>().UpdateAsync(payment);
    }

    private async Task<bool> AMinuteLaterAndOpenAsync(int orderId)
    {
        await AMinuteLaterAsync();

        return await OpenAsync(orderId);
    }

    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    public async Task OpeningAnUnpaidOrderWithALivePaymentBringsItInStep(string storedState)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, state: storedState);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var changed = await OpenAsync(order.Id);

        changed.Should().BeTrue();
        Requests.Should().ContainSingle().Which.PaymentId.Should().Be(PAYMENT_ID);
        await AssertPaidExactlyOnceAsync(order);
    }

    [Test]
    public async Task PaymentIsCheckedAtMostOnceAMinuteHoweverOftenTheOrderIsOpened()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CREATED);

        (await OpenAsync(order.Id)).Should().BeFalse("nothing has changed");
        await OpenAsync(order.Id);
        await OpenAsync(order.Id);

        Requests.Should().ContainSingle();

        await AMinuteLaterAsync();
        await OpenAsync(order.Id);

        Requests.Should().HaveCount(2);
    }

    [Test]
    public async Task WhileGoPayDoesNotAnswerThePageDoesNotWaitForItWithEveryOpening()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay did not answer GET /payments/300000001 within 10 seconds"));

        (await OpenAsync(order.Id)).Should().BeFalse();
        await OpenAsync(order.Id);

        Requests.Should().ContainSingle();
        await AssertUnpaidAndPayableAsync(order);
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    public async Task PaymentThatHasNothingToWaitForIsNeverAskedAbout(string storedState)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, state: storedState);
        GoPayAnswers(payment, storedState);

        //a paid payment was dealt with: its note is written
        var noteKey = GoPayDefaults.GetNoteClaimKey(PAYMENT_ID, GoPayDefaults.PaymentState.PAID);
        (await Get<GoPayClaimService>().TryClaimAsync(noteKey, order.Id)).Should().BeTrue();
        await Get<GoPayClaimService>().CompleteAsync(noteKey);

        (await OpenAsync(order.Id)).Should().BeFalse();

        Requests.Should().BeEmpty();
        RefundListRequests.Should().BeEmpty();
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    public async Task OpeningAnUnpaidOrderWhosePaidPaymentDidNotReachItBringsItInStep(string storedState)
    {
        //the request that learnt of the payment stored its state and died before it marked the order
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, state: storedState);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        (await OpenAsync(order.Id)).Should().BeTrue();

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await AMinuteLaterAndOpenAsync(order.Id)).Should().BeFalse("there is nothing to wait for any more");
        Requests.Should().ContainSingle();
    }

    [Test]
    public async Task CheckOfOnePaymentDoesNotPutBackWhatAnotherRequestStoredForTheNextOne()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        var newer = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);

        //GoPay takes its time about the newer payment; meanwhile a notification stores that the older one is paid
        GoPayAnswers(SECOND_PAYMENT_ID, async () =>
        {
            var record = await ReloadPaymentAsync();
            record.State = GoPayDefaults.PaymentState.PAID;
            await Get<GoPayPaymentRecordService>().UpdateAsync(record);

            return Details(newer, GoPayDefaults.PaymentState.CREATED);
        });
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay did not answer"));

        await OpenAsync(order.Id);

        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.PAID);
    }

    [Test]
    public async Task OnlyTheLivePaymentOfSeveralIsChecked()
    {
        var order = await CreateOrderAsync();
        var expired = await CreatePaymentAsync(order, state: GoPayDefaults.PaymentState.TIMEOUTED);
        var live = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(expired, GoPayDefaults.PaymentState.TIMEOUTED);
        GoPayAnswers(live, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        (await OpenAsync(order.Id)).Should().BeTrue("the payment is now waiting for its result");

        Requests.Should().ContainSingle().Which.PaymentId.Should().Be(SECOND_PAYMENT_ID);
    }

    [Test]
    public async Task OpeningAPaidOrderWithARequestedRefundRecordsTheSettledRefund()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RefundAsync(order);
        GoPayMovesRefund(REFUND_ID, GoPayDefaults.RefundState.SUCCESS);
        await GoPayAnswersWithRefundStateAsync();
        await AMinuteLaterAsync();

        (await OpenAsync(order.Id)).Should().BeTrue();

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Refunded);

        //nothing is left to wait for
        await AMinuteLaterAsync();
        Requests.Clear();
        (await OpenAsync(order.Id)).Should().BeFalse();
        Requests.Should().BeEmpty();
    }

    [Test]
    public async Task OrderOfAnotherPaymentMethodIsNotTouched()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");
        await CreatePaymentAsync(order);

        (await OpenAsync(order.Id)).Should().BeFalse();
        (await Get<GoPayOrderOpenedService>().CheckAsync(null)).Should().BeFalse();

        Requests.Should().BeEmpty();
    }

    [Test]
    public async Task OrderWithoutAGoPayPaymentIsNotAskedAbout()
    {
        var order = await CreateOrderAsync();

        (await OpenAsync(order.Id)).Should().BeFalse();

        Requests.Should().BeEmpty();
    }
}

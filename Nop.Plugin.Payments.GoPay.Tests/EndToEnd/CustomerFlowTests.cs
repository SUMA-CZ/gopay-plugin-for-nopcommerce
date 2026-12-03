using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Orders;
using Nop.Services.Payments;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.EndToEnd;

/// <summary>
/// The customer's way through the plugin with all its parts together: the order is placed by nopCommerce,
/// the payment is created, the customer returns, GoPay notifies, the schedule task reads the event log
/// </summary>
[TestFixture]
public class CustomerFlowTests : EndToEndTest
{
    [Test]
    public async Task OrderIsPaidOnceWhateverSignalsCome()
    {
        //place order, start payment: GoPay answers "created" and the customer is sent to the gateway
        var order = await PlaceOrderAsync(123.45M);
        var gatewayUrl = await PostProcessPaymentAsync(order);

        var goPayPayment = GoPay.Payments.Should().ContainSingle().Subject;
        gatewayUrl.Should().Be(goPayPayment.GatewayUrl);
        var sent = GoPay.CreateRequests.Should().ContainSingle().Subject;
        sent.Value<string>("order_number").Should().Be(order.CustomOrderNumber);
        sent.Value<long>("amount").Should().Be(12345);
        sent.Value<string>("currency").Should().Be("USD");

        var payment = (await GetPaymentsAsync(order.Id)).Should().ContainSingle().Subject;
        payment.GoPayPaymentId.Should().Be(goPayPayment.Id);
        payment.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        payment.OrderNumber.Should().Be(order.CustomOrderNumber);
        payment.AmountInMinorUnits.Should().Be(12345);
        payment.LastResponse.Should().NotContain("payment_secret");
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle(note => note.Contains(payment.GoPayPaymentId));
        (await GetService<IPaymentService>().CanRePostProcessPaymentAsync(await ReloadOrderAsync(order.Id))).Should().BeTrue();

        //the customer comes back without having paid: "not completed", with a way to continue
        var notCompleted = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.NotCompleted);
        notCompleted.OrderId.Should().Be(order.Id);
        notCompleted.CanPayAgain.Should().BeTrue();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);

        //continuing leads to the same payment
        (await PayAgainAsync(order.Id)).Should().BeOfType<RedirectResult>().Which.Url.Should().Be(gatewayUrl);
        GoPay.Payments.Should().ContainSingle();

        //the customer pays; GoPay notifies
        GoPay.Pay(payment.GoPayPaymentId);
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Complete, "nothing is to be shipped");
        (await GetPaymentsAsync(order.Id)).Single().State.Should().Be(GoPayDefaults.PaymentState.PAID);

        //a later return leads to nopCommerce's "order completed" page
        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);

        //the notification again, and the event log with the same "paid" event, change nothing
        var notes = await GetOrderNotesAsync(order.Id);
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);
        await RunEventLogTaskAsync();

        var paidEvent = (await GetEventsAsync()).Should().ContainSingle().Subject;
        paidEvent.Type.Should().Be(GoPayDefaults.EventType.PAYMENTS_PAID);
        paidEvent.GoPayPaymentId.Should().Be(payment.GoPayPaymentId);
        paidEvent.ProcessedOnUtc.Should().NotBeNull();

        await RunEventLogTaskAsync();

        (await GetEventsAsync()).Should().ContainSingle("an event read again is not stored again");
        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await GetOrderNotesAsync(order.Id)).Should().Equal(notes);
        (await GetAlertsAsync()).Should().BeEmpty();

        //nothing is left to pay
        (await GetService<IPaymentService>().CanRePostProcessPaymentAsync(await ReloadOrderAsync(order.Id))).Should().BeFalse();
        (await PayAgainAsync(order.Id)).Should().BeOfType<RedirectToRouteResult>();
        GoPay.Payments.Should().ContainSingle();
    }

    [Test]
    public async Task OrderIsPaidByTheEventLogAloneWhenNoOtherSignalComes()
    {
        var order = await PlaceOrderAsync();
        await PostProcessPaymentAsync(order);
        var payment = (await GetPaymentsAsync(order.Id)).Single();

        GoPay.Pay(payment.GoPayPaymentId);
        await RunEventLogTaskAsync();

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await GetEventsAsync()).Should().ContainSingle().Which.ProcessedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task PaidOrderIsRefundedWhenGoPaySettlesTheRequestedRefund()
    {
        var order = await PlaceOrderAsync(80M);
        await PostProcessPaymentAsync(order);
        var payment = (await GetPaymentsAsync(order.Id)).Single();
        GoPay.Pay(payment.GoPayPaymentId);
        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);

        //the merchant clicks "Refund": GoPay takes the request, the merchant gets a notice and the order stays paid
        var paid = await ReloadOrderAsync(order.Id);
        var orderProcessingService = GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context);
        (await orderProcessingService.RefundAsync(paid)).Should().BeEmpty("an accepted request is no error");

        var refund = GoPay.Payments.Single().Refunds.Should().ContainSingle().Subject;
        refund.Value<long>("amount").Should().Be(payment.AmountInMinorUnits);
        Context.Get<GoPayRefundNoticeService>().Take(order.Id).Should().ContainSingle().Which.Should().Contain(refund.Value<string>("id"));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);

        //GoPay settles it; the event log brings the news
        GoPay.SettleRefund(payment.GoPayPaymentId, refund.Value<string>("id"));
        await RunEventLogTaskAsync();

        var refunded = await ReloadOrderAsync(order.Id);
        refunded.PaymentStatus.Should().Be(PaymentStatus.Refunded);
        refunded.RefundedAmount.Should().Be(paid.OrderTotal);
        (await GetEventsAsync()).Should().OnlyContain(goPayEvent => goPayEvent.ProcessedOnUtc != null);
        (await GetAlertsAsync()).Should().BeEmpty();

        //a second run changes nothing
        await RunEventLogTaskAsync();
        (await ReloadOrderAsync(order.Id)).RefundedAmount.Should().Be(paid.OrderTotal);
    }

    [Test]
    public async Task DeclinedPaymentIsFollowedByANewOneThatIsPaid()
    {
        var order = await PlaceOrderAsync(50M);
        await PostProcessPaymentAsync(order);
        var first = (await GetPaymentsAsync(order.Id)).Single();

        //the card is declined: GoPay reports the payment cancelled with a failed charge
        GoPay.Decline(first.GoPayPaymentId);

        var failed = ShouldBePage(await ReturnAsync(first.GoPayPaymentId), PaymentResultPage.Failed);
        failed.CanPayAgain.Should().BeTrue();
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.OrderStatus.Should().Be(OrderStatus.Pending, "an order is never cancelled by the plugin");
        var failedSentence = GoPayLocaleService.LoadResources("en")["Plugins.Payments.GoPay.Sync.State.Failed"];
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle(note => note.Contains(failedSentence))
            .Which.Should().Contain("Issuer declined the authorisation");

        //pay again: a new payment
        var redirect = (await PayAgainAsync(order.Id)).Should().BeOfType<RedirectResult>().Subject;

        GoPay.Payments.Should().HaveCount(2);
        var payments = await GetPaymentsAsync(order.Id);
        payments.Should().HaveCount(2);
        var second = payments[1];
        second.GoPayPaymentId.Should().NotBe(first.GoPayPaymentId);
        second.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        redirect.Url.Should().Be(second.GatewayUrl).And.NotBe(first.GatewayUrl);

        //the second payment is paid
        GoPay.Pay(second.GoPayPaymentId);
        (await NotifyAsync(second.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);

        await ShouldBePaidOnceAsync(order, second.GoPayPaymentId);
        ShouldBeOrderCompletedPage(await ReturnAsync(second.GoPayPaymentId), order);

        //the events of both payments change nothing more
        await RunEventLogTaskAsync();

        (await GetEventsAsync()).Should().HaveCount(2).And.OnlyContain(goPayEvent => goPayEvent.ProcessedOnUtc != null);
        await ShouldBePaidOnceAsync(order, second.GoPayPaymentId);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task RetryPaymentOfNopCommerceCreatesTheNewPaymentToo()
    {
        var order = await PlaceOrderAsync();
        await PostProcessPaymentAsync(order);
        var first = (await GetPaymentsAsync(order.Id)).Single();
        GoPay.Cancel(first.GoPayPaymentId);
        ShouldBePage(await ReturnAsync(first.GoPayPaymentId), PaymentResultPage.Cancelled);

        //the "Retry payment" button of nopCommerce's order page
        var stored = await ReloadOrderAsync(order.Id);
        (await GetService<IPaymentService>().CanRePostProcessPaymentAsync(stored)).Should().BeTrue();
        var gatewayUrl = await PostProcessPaymentAsync(stored);

        var second = (await GetPaymentsAsync(order.Id)).Should().HaveCount(2).And.Subject.Last();
        gatewayUrl.Should().Be(second.GatewayUrl);
    }

    [Test]
    public async Task RejectedCredentialsLeadToThePaymentFailedPageOneAlertAndAHiddenOption()
    {
        var order = await PlaceOrderAsync();
        GoPay.RejectCredentials = true;

        var url = await PostProcessPaymentAsync(order);

        //"payment failed", the order unpaid and untouched
        url.Should().Be(GetFailedPageUrl(order.Id));
        (await GetPaymentsAsync(order.Id)).Should().BeEmpty();
        GoPay.Payments.Should().BeEmpty();
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.OrderStatus.Should().Be(OrderStatus.Pending);
        var failedSentence = GoPayLocaleService.LoadResources("en")["Plugins.Payments.GoPay.Payment.Failed.CredentialsRejected"];
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle(note => note.StartsWith(failedSentence));

        //one alert
        var alert = (await GetAlertsAsync()).Should().ContainSingle().Subject;
        alert.LogLevel.Should().Be(LogLevel.Error);
        alert.ShortMessage.Should().StartWith($"[GoPay] Alert [credentials-rejected]: {failedSentence} ")
            .And.Contain($" Order: {order.CustomOrderNumber} (ID {order.Id}) ")
            .And.EndWith(" GoPay: HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret");

        //the credentials are marked rejected and the option leaves the checkout
        var accountState = await NewRequest().Get<GoPayAccountStateService>().GetAsync(false, GO_ID);
        accountState.CredentialsAccepted.Should().BeFalse();
        accountState.CredentialsError.Should().Be("HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret");
        (await IsOfferedAsync(await CreateCartAsync(10M))).Should().BeFalse();

        //the page the customer lands on offers to try again; trying again fails the same way and does not alert again
        var page = ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.Failed);
        page.CanPayAgain.Should().BeTrue();
        var again = (await PayAgainAsync(order.Id)).Should().BeOfType<RedirectToRouteResult>().Subject;
        again.RouteName.Should().Be(GoPayDefaults.Route.PaymentFailed);
        again.RouteValues["orderId"].Should().Be(order.Id);

        (await GetAlertsAsync()).Should().ContainSingle("the merchant is alerted when the credentials stop being accepted, not with every attempt");
        (await GetOrderNotesAsync(order.Id)).Count(note => note.StartsWith(failedSentence)).Should().Be(2, "every failed attempt has its note");

        //neither does the schedule task: it leaves the account alone until the configuration page is saved again
        var requests = GoPay.Requests.Count;
        await RunEventLogTaskAsync();
        await RunEventLogTaskAsync();

        GoPay.Requests.Should().HaveCount(requests);
        (await GetAlertsAsync()).Should().ContainSingle();
    }
}

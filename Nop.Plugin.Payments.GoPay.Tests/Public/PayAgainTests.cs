using System.Reflection;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Http;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The pay-again action (PAY-6): who may pay which order again, and whether the customer continues
/// with the payment the order has or gets a new one
/// </summary>
[TestFixture]
public class PayAgainTests : PublicTest
{
    private void ShouldNotHaveStartedAnyPayment()
    {
        PaymentService.Verify(service => service.StartAsync(It.IsAny<Order>()), Times.Never);
    }

    private void ShouldHaveCreatedANewPayment(IActionResult result, Order order)
    {
        ShouldBeRedirectTo(result, NEW_GATEWAY_URL);
        PaymentService.Verify(service => service.StartAsync(It.Is<Order>(started => started.Id == order.Id)), Times.Once);
    }

    #region The action

    [Test]
    public void ActionAcceptsOnlyAPostWithTheAntiforgeryToken()
    {
        var action = typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.PayAgain));

        action.GetCustomAttribute<HttpPostAttribute>().Should().NotBeNull();
        typeof(GoPayPublicController).GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>().Should().NotBeNull();
        action.GetCustomAttribute<IgnoreAntiforgeryTokenAttribute>().Should().BeNull();
        action.GetParameters().Select(parameter => parameter.Name).Should().Equal(new[] { "orderId" }, "the amount and the currency come from the stored order");
    }

    #endregion

    #region Who may pay which order

    [Test]
    public async Task OrderOfAnotherCustomerIsNotPaid()
    {
        var order = await CreateOrderAsync(customer: await GetOtherCustomerAsync());
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);

        ShouldBeHomePage(await PayAgainAsync(order.Id));

        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task OrderOfAnotherStoreIsNotPaid()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        VisitAnotherStore();

        ShouldBeHomePage(await PayAgainAsync(order.Id));

        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task OrderOfAnotherPaymentMethodIsNotPaid()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");
        await CreatePaymentAsync(order);

        ShouldBeHomePage(await PayAgainAsync(order.Id));

        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task DeletedOrderIsNotPaid()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ChangeOrderAsync(order, deleted => deleted.Deleted = true);

        ShouldBeHomePage(await PayAgainAsync(order.Id));

        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task OrderThatDoesNotExistIsNotPaid()
    {
        ShouldBeHomePage(await PayAgainAsync(int.MaxValue));

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task CancelledOrderIsNotPaid()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);

        var model = ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.OrderCancelled);

        ShouldOfferPayingAgain(model, null);
        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task PaidOrderIsNotPaid()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAID);
        await ChangeOrderAsync(order, paid => paid.PaymentStatus = PaymentStatus.Paid);

        ShouldBeOrderCompletedPage(await PayAgainAsync(order.Id), order);

        ShouldNotHaveStartedAnyPayment();
        StatusChecks.Should().BeEmpty();
    }

    [TestCase(PaymentStatus.Authorized)]
    [TestCase(PaymentStatus.Refunded)]
    [TestCase(PaymentStatus.PartiallyRefunded)]
    [TestCase(PaymentStatus.Voided)]
    public async Task OrderWithNothingToPayLeadsToTheOrderPageOfNopCommerce(PaymentStatus paymentStatus)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.REFUNDED);
        GoPayReports(payment, GoPayDefaults.PaymentState.REFUNDED);
        await ChangeOrderAsync(order, changed => changed.PaymentStatus = paymentStatus);

        ShouldBeRedirectToRoute(await PayAgainAsync(order.Id), NopRouteNames.Standard.ORDER_DETAILS, order.Id);

        ShouldNotHaveStartedAnyPayment();
    }

    #endregion

    #region The status check comes first

    [Test]
    public async Task NewestPaymentIsCheckedWithGoPayBeforeAnythingIsDecided()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.TIMEOUTED, TimeSpan.FromHours(3));
        var newest = await CreatePaymentAsync(order);
        GoPayReports(newest, GoPayDefaults.PaymentState.CREATED);

        await PayAgainAsync(order.Id);

        StatusChecks.Should().Equal((newest.GoPayPaymentId, GoPayDefaults.SignalSource.PAY_AGAIN));
    }

    [Test]
    public async Task OlderPaymentsThatCanStillBecomePaidAreCheckedToo()
    {
        var order = await CreateOrderAsync();
        var untouched = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CREATED, TimeSpan.FromMinutes(50));
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED, TimeSpan.FromMinutes(40));
        var newest = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED);
        GoPayReports(untouched, GoPayDefaults.PaymentState.TIMEOUTED);
        GoPayReports(newest, GoPayDefaults.PaymentState.CANCELED);

        var result = await PayAgainAsync(order.Id);

        StatusChecks.Select(check => check.GoPayPaymentId).Should().Equal(newest.GoPayPaymentId, untouched.GoPayPaymentId);
        ShouldHaveCreatedANewPayment(result, order);
    }

    [Test]
    public async Task PayingAgainIsRefusedWhileThePaymentIsWaitingForItsResult()
    {
        //the shop still has "created" stored; GoPay says the customer has chosen a way to pay
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        var model = ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Waiting);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task PayingAgainIsRefusedWhileAnOlderPaymentIsWaitingForItsResult()
    {
        var order = await CreateOrderAsync();
        var older = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CREATED, TimeSpan.FromMinutes(30));
        var newest = await CreatePaymentAsync(order);
        GoPayReports(older, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        GoPayReports(newest, GoPayDefaults.PaymentState.CREATED);

        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Waiting);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task PayingAgainIsRefusedWhileTheStoredStateSaysWaitingAndGoPayCannotBeAsked()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        GoPayCannotBeAsked(payment);

        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Waiting);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task OrderFoundPaidByTheStatusCheckLeadsToTheOrderCompletedPage()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID);

        ShouldBeOrderCompletedPage(await PayAgainAsync(order.Id), order);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task OrderCancelledWhileItsPaymentArrivedSaysThatTheShopWillGetInTouch()
    {
        //the order is cancelled between the page and the click
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .Returns(async () =>
            {
                await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);

                return new GoPaySyncResult { Outcome = GoPaySyncOutcome.Synchronized, Payment = payment, Order = order, State = GoPayDefaults.PaymentState.PAID };
            });

        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.OrderCancelledPaid);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task PaidPaymentWhoseOrderIsBeingMarkedByAnotherRequestStopsPayingAgain()
    {
        //GoPay has the money and the order is not marked yet: a new payment would charge the customer twice
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReportsPaidWhileAnotherRequestIsMarkingTheOrder(payment);

        var model = ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Verifying);

        ShouldOfferPayingAgain(model, null);
        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task ResultThatSaysAnotherRequestIsMarkingTheOrderStopsPayingAgainWhateverIsStored()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .ReturnsAsync(new GoPaySyncResult { Outcome = GoPaySyncOutcome.NotChecked, Failure = GoPaySyncFailure.EffectInProgress, Payment = payment, Order = order });

        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Verifying);

        ShouldNotHaveStartedAnyPayment();
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED)]
    public async Task PaymentStoredAsPaidStopsPayingAgainAlsoWhenGoPayCannotBeAsked(string state)
    {
        //an earlier signal found the payment paid and could not mark the order; the next signal will
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, state);
        GoPayCannotBeAsked(payment);

        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Verifying);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task AnswerThePluginRefusedToActOnStopsPayingAgain()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED, outcome: GoPaySyncOutcome.Refused);

        var model = ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Verifying);

        ShouldOfferPayingAgain(model, null);
        ShouldNotHaveStartedAnyPayment();
    }

    #endregion

    #region The same payment or a new one

    [Test]
    public async Task CustomerContinuesWithThePaymentNobodyTriedToPay()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);

        ShouldBeRedirectTo(await PayAgainAsync(order.Id), payment.GatewayUrl);

        ShouldNotHaveStartedAnyPayment();
    }

    [Test]
    public async Task CustomerContinuesWithTheUntouchedPaymentAlsoWhenGoPayCannotBeAsked()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayCannotBeAsked(payment);

        ShouldBeRedirectTo(await PayAgainAsync(order.Id), payment.GatewayUrl);

        ShouldNotHaveStartedAnyPayment();
    }

    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    public async Task PaymentThatEndedIsFollowedByANewOne(string state)
    {
        //the shop still has "created" stored; the status check finds out that the payment ended
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, state);

        ShouldHaveCreatedANewPayment(await PayAgainAsync(order.Id), order);
    }

    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    public async Task WaitingPaymentThatEndedIsFollowedByANewOne(string state)
    {
        //an attempt GoPay kept waiting for (for example an unfinished Skip Pay one) has expired or was declined since
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, TimeSpan.FromHours(14));
        GoPayReports(payment, state);

        ShouldHaveCreatedANewPayment(await PayAgainAsync(order.Id), order);
    }

    [Test]
    public async Task ExpiredPaymentIsFollowedByANewOne()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, age: TimeSpan.FromMinutes(61));
        GoPayCannotBeAsked(payment);

        ShouldHaveCreatedANewPayment(await PayAgainAsync(order.Id), order);
    }

    [Test]
    public async Task PaymentThatNoLongerMatchesTheOrderIsFollowedByANewOne()
    {
        var order = await CreateOrderAsync(100M);
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);
        await ChangeOrderAsync(order, changed => changed.OrderTotal = 120M);

        ShouldHaveCreatedANewPayment(await PayAgainAsync(order.Id), order);
    }

    [Test]
    public async Task OrderWithoutAnyPaymentGetsANewOne()
    {
        //the payment could not be created when the order was placed
        var order = await CreateOrderAsync();

        ShouldHaveCreatedANewPayment(await PayAgainAsync(order.Id), order);
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task NewPaymentIsCreatedForTheOrderAsItIsAfterTheStatusCheck()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CANCELED);
        Order started = null;
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>()))
            .Callback((Order startedOrder) => started = startedOrder)
            .ReturnsAsync(new GoPayStartResult { Success = true, RedirectUrl = NEW_GATEWAY_URL });

        await PayAgainAsync(order.Id);

        started.Id.Should().Be(order.Id);
        started.OrderTotal.Should().Be(order.OrderTotal);
        started.PaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    #endregion

    #region A payment that cannot be created

    [Test]
    public async Task FailedCreationLeadsToThePaymentFailedPage()
    {
        var order = await CreateOrderAsync();
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>()))
            .ReturnsAsync(new GoPayStartResult { Success = false, RedirectUrl = "/en/gopay/payment-failed/1" });

        ShouldBeRedirectToRoute(await PayAgainAsync(order.Id), GoPayDefaults.Route.PaymentFailed, order.Id);
    }

    [Test]
    public async Task CreationWithoutAResultLeadsToThePaymentFailedPage()
    {
        var order = await CreateOrderAsync();
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ReturnsAsync((GoPayStartResult)null);

        ShouldBeRedirectToRoute(await PayAgainAsync(order.Id), GoPayDefaults.Route.PaymentFailed, order.Id);
    }

    [Test]
    public async Task SuccessWithoutAnAddressLeadsToThePaymentFailedPage()
    {
        var order = await CreateOrderAsync();
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ReturnsAsync(new GoPayStartResult { Success = true });

        ShouldBeRedirectToRoute(await PayAgainAsync(order.Id), GoPayDefaults.Route.PaymentFailed, order.Id);
    }

    [Test]
    public async Task UnexpectedFailureLeadsToTheOrderPageOfNopCommerceAndNotToAnErrorPage()
    {
        var order = await CreateOrderAsync();
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ThrowsAsync(new InvalidOperationException("the database is away"));

        IActionResult result = null;
        await FluentActions.Awaiting(async () => result = await PayAgainAsync(order.Id)).Should().NotThrowAsync();

        ShouldBeRedirectToRoute(result, NopRouteNames.Standard.ORDER_DETAILS, order.Id);
    }

    [Test]
    public async Task FailureOfTheStatusCheckLeadsToTheOrderPageOfNopCommerceAndNothingIsCharged()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .ThrowsAsync(new InvalidOperationException("the database is away"));

        ShouldBeRedirectToRoute(await PayAgainAsync(order.Id), NopRouteNames.Standard.ORDER_DETAILS, order.Id);

        ShouldNotHaveStartedAnyPayment();
    }

    #endregion

    #region Fallback currency

    /// <summary>
    /// The shop accepts EUR only and charges it as the fallback currency; the customer shops in GBP
    /// </summary>
    private async Task<Order> CreateOrderChargedInTheFallbackCurrencyAsync(decimal rate)
    {
        await SetCurrencyAsync("EUR", rate: rate);
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });

        return await CreateOrderAsync(100M, "GBP", 0.75M);
    }

    /// <summary>
    /// Let the stand-in of the payment service do what the real one does by its contract: continue with the payment
    /// the pay-again rules find, otherwise store a new payment for what the currency rules charge at this moment
    /// </summary>
    private void PaymentServiceFollowsItsContract()
    {
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>()))
            .Returns(async (Order order) =>
            {
                var reusable = await Get<GoPayPayAgainService>().FindReusablePaymentAsync(order);
                var payment = reusable ?? await CreatePaymentAsync(order);

                return new GoPayStartResult { Success = true, RedirectUrl = payment.GatewayUrl, Payment = payment, Continued = reusable is not null };
            });
    }

    [Test]
    public async Task UntouchedPaymentInTheFallbackCurrencyIsContinuedAlsoAfterTheRateChanged()
    {
        //its amount still equals the order total multiplied by the rate stored on its record; today's rate is not compared
        var order = await CreateOrderChargedInTheFallbackCurrencyAsync(0.9M);
        var payment = await CreatePaymentAsync(order);
        payment.CurrencyCode.Should().Be("EUR");
        payment.Rate.Should().Be(0.9M);
        payment.AmountInMinorUnits.Should().Be(9000);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);
        await SetCurrencyAsync("EUR", rate: 0.95M);
        PaymentServiceFollowsItsContract();

        ShouldBeRedirectTo(await PayAgainAsync(order.Id), payment.GatewayUrl);

        (await Get<GoPayPaymentRecordService>().GetByOrderIdAsync(order.Id)).Should().ContainSingle();
    }

    [TestCase(GoPayDefaults.PaymentState.CANCELED, 1)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED, 1)]
    [TestCase(GoPayDefaults.PaymentState.CREATED, 61)]
    public async Task NewPaymentInTheFallbackCurrencyIsChargedAtTheRateOfThatMoment(string state, int ageInMinutes)
    {
        var order = await CreateOrderChargedInTheFallbackCurrencyAsync(0.9M);
        var first = await CreatePaymentAsync(order, age: TimeSpan.FromMinutes(ageInMinutes));
        GoPayReports(first, state);
        await SetCurrencyAsync("EUR", rate: 0.95M);
        PaymentServiceFollowsItsContract();

        var result = await PayAgainAsync(order.Id);

        var payments = await Get<GoPayPaymentRecordService>().GetByOrderIdAsync(order.Id);
        payments.Should().HaveCount(2);
        var second = payments.First();
        second.Id.Should().NotBe(first.Id);
        second.CurrencyCode.Should().Be("EUR");
        second.Rate.Should().Be(0.95M);
        second.AmountInMinorUnits.Should().Be(9500);
        ShouldBeRedirectTo(result, second.GatewayUrl);

        //the first payment keeps what it was created with
        var stored = payments.Last();
        stored.Rate.Should().Be(0.9M);
        stored.AmountInMinorUnits.Should().Be(9000);
    }

    [Test]
    public async Task PaymentInACurrencyThatIsNoLongerChargedIsFollowedByANewOne()
    {
        //the merchant accepts GBP from now on: the customer is charged in the currency of the order, not in the fallback currency
        var order = await CreateOrderChargedInTheFallbackCurrencyAsync(0.9M);
        var first = await CreatePaymentAsync(order);
        GoPayReports(first, GoPayDefaults.PaymentState.CREATED);
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR", "GBP"]);
        PaymentServiceFollowsItsContract();

        var result = await PayAgainAsync(order.Id);

        var second = (await Get<GoPayPaymentRecordService>().GetByOrderIdAsync(order.Id)).First();
        second.Id.Should().NotBe(first.Id);
        second.CurrencyCode.Should().Be("GBP");
        second.AmountInMinorUnits.Should().Be(7500);
        ShouldBeRedirectTo(result, second.GatewayUrl);
    }

    #endregion
}

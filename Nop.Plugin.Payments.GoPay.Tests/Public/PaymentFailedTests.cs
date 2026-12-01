using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Http;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Public;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The "payment failed" page of an order whose payment could not be created (PAY-5). GoPay is not asked here
/// </summary>
[TestFixture]
public class PaymentFailedTests : PublicTest
{
    [Test]
    public async Task OrderWhosePaymentCouldNotBeCreatedShowsThePaymentFailedPageWithAWayToTryAgain()
    {
        var order = await CreateOrderAsync();

        var model = ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.Failed);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, "PayAgain");
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public void PageIsAddressedByTheOrderIdentifierAlone()
    {
        //GoPayPaymentService and GoPayPaymentMethod.PostProcessPaymentAsync build the address from the route and the order identifier
        typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.PaymentFailed)).GetParameters()
            .Select(parameter => (parameter.Name, parameter.ParameterType))
            .Should().Equal(("orderId", typeof(int)));
    }

    [Test]
    public async Task OrderOfAnotherCustomerLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync(customer: await GetOtherCustomerAsync());

        ShouldBeHomePage(await OpenPaymentFailedAsync(order.Id));
    }

    [Test]
    public async Task OrderOfAnotherStoreLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync();
        VisitAnotherStore();

        ShouldBeHomePage(await OpenPaymentFailedAsync(order.Id));
    }

    [Test]
    public async Task OrderOfAnotherPaymentMethodLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");

        ShouldBeHomePage(await OpenPaymentFailedAsync(order.Id));
    }

    [Test]
    public async Task DeletedOrUnknownOrderLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, deleted => deleted.Deleted = true);

        ShouldBeHomePage(await OpenPaymentFailedAsync(order.Id));
        ShouldBeHomePage(await OpenPaymentFailedAsync(int.MaxValue));
        ShouldBeHomePage(await OpenPaymentFailedAsync(0));
    }

    [Test]
    public async Task OrderPaidMeanwhileLeadsToTheOrderCompletedPage()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, paid => paid.PaymentStatus = PaymentStatus.Paid);

        ShouldBeOrderCompletedPage(await OpenPaymentFailedAsync(order.Id), order);
    }

    [Test]
    public async Task OrderCancelledMeanwhileShowsThatItWasCancelled()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);

        var model = ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.OrderCancelled);

        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task OrderWithAPaymentWaitingForItsResultShowsTheWaitingPage()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        var model = ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.Waiting);

        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task OrderWithAPaidPaymentThatIsNotMarkedYetShowsTheVerifyingPage()
    {
        //nothing failed and nothing is to be paid again: the next signal marks the order as paid
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED, TimeSpan.FromHours(2));
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAID);

        var model = ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.Verifying);

        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task FailureOfThePageLeadsToTheOrderPageOfNopCommerceAndNotToAnErrorPage()
    {
        var order = await CreateOrderAsync();
        Context.Mock<GoPayPublicModelFactory>()
            .Setup(factory => factory.PreparePaymentResultModelAsync(It.IsAny<PaymentResultPage>(), It.IsAny<Order>()))
            .ThrowsAsync(new InvalidOperationException("no texts"));

        IActionResult result = null;
        await FluentActions.Awaiting(async () => result = await OpenPaymentFailedAsync(order.Id)).Should().NotThrowAsync();

        ShouldBeRedirectToRoute(result, NopRouteNames.Standard.ORDER_DETAILS, order.Id);
    }
}

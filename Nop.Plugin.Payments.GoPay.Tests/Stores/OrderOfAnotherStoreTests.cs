using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Public;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Stores;

/// <summary>
/// A customer of one store does not pay an order of another store (MS-2) through nopCommerce's own order page either.
/// nopCommerce shows that page for the customer's order in every store and asks the payment method whether to offer
/// "Retry payment"; the same answer guards the request the button sends
/// </summary>
[TestFixture]
public class OrderOfAnotherStoreTests : PublicTest
{
    [TearDown]
    public void NothingWasAskedOfGoPay()
    {
        Context.Http.Requests.Should().BeEmpty();
        StatusChecks.Should().BeEmpty();
        PaymentService.Verify(service => service.StartAsync(It.IsAny<Order>()), Times.Never);
    }

    [Test]
    public async Task OrderPageOfItsOwnStoreOffersPayingAgain()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);

        (await Context.Create<GoPayPaymentMethod>().CanRePostProcessPaymentAsync(order)).Should().BeTrue();
    }

    [Test]
    public async Task OrderPageOfAnotherStoreDoesNotOfferPayingAgain()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        VisitAnotherStore();

        (await Context.Create<GoPayPaymentMethod>().CanRePostProcessPaymentAsync(order)).Should().BeFalse("the order was placed in another store");

        //the order itself can be paid, in its own store
        (await Get<GoPayPayAgainService>().CanPayAsync(order)).Should().BeTrue();
    }
}

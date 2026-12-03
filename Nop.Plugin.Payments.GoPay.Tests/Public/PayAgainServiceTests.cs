using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Payments;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The rules for paying an order again (PAY-6): which order can be paid (what CanRePostProcessPaymentAsync answers)
/// and when the customer continues with the payment the order already has. Neither rule calls GoPay
/// </summary>
[TestFixture]
public class PayAgainServiceTests : PublicTest
{
    [TearDown]
    public void NothingWasAskedOfGoPay()
    {
        Context.Http.Requests.Should().BeEmpty("the rules work with what the shop has stored");
        StatusChecks.Should().BeEmpty();
    }

    #region Which order can be paid

    private async Task<bool> CanPayAsync(Order order)
    {
        var canPay = await Get<GoPayPayAgainService>().CanPayAsync(order);

        //the payment method class answers nopCommerce with the same rule
        (await Context.Create<GoPayPaymentMethod>().CanRePostProcessPaymentAsync(order)).Should().Be(canPay);

        return canPay;
    }

    [Test]
    public async Task UnpaidOrderCanBePaid()
    {
        (await CanPayAsync(await CreateOrderAsync())).Should().BeTrue();
    }

    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase("A_STATE_ADDED_LATER")]
    public async Task UnpaidOrderWhosePaymentIsNotUnderWayCanBePaid(string state)
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state);

        (await CanPayAsync(order)).Should().BeTrue();
    }

    [Test]
    public async Task OrderCannotBePaidWhileItsPaymentIsWaitingForItsResult()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        (await CanPayAsync(order)).Should().BeFalse();
        (await Get<GoPayPayAgainService>().HasPaymentUnderWayAsync(order)).Should().BeTrue();
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED)]
    [TestCase("paid")]
    public async Task OrderCannotBePaidOnceOneOfItsPaymentsWasPaid(string state)
    {
        //the order itself is still unpaid: it is being marked by another request, or marking it failed and the next signal repeats it
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state, TimeSpan.FromHours(2));
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED);

        (await CanPayAsync(order)).Should().BeFalse();
        (await Get<GoPayPayAgainService>().HasPaidPaymentAsync(order)).Should().BeTrue();
        (await Get<GoPayPayAgainService>().HasPaymentUnderWayAsync(order)).Should().BeFalse();
    }

    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    [TestCase("A_STATE_ADDED_LATER")]
    public async Task PaymentInAnotherStateIsNotAPaidOne(string state)
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state);

        (await Get<GoPayPayAgainService>().HasPaidPaymentAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task OrderCannotBePaidWhileAnOlderPaymentIsWaitingForItsResult()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, TimeSpan.FromHours(2));
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED);

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task PaymentThatCannotBeUnderWayAnyMoreDoesNotStandInTheWayForEver()
    {
        //its state was never read again: its credentials were removed, or GoPay does not know it
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, GoPayDefaults.PaymentUnderWayLimit + TimeSpan.FromHours(1));

        (await CanPayAsync(order)).Should().BeTrue();
        (await Get<GoPayPayAgainService>().HasPaymentUnderWayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task PaymentStandsInTheWayForAsLongAsGoPayWaitsForABankTransfer()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, GoPayDefaults.BankTransferWait);

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task OrderCannotBePaidWhileThePluginIsKeptFromItsCustomerOrItsStore()
    {
        //the limits of the plugin to customer roles and to stores; nopCommerce then does not load it for the customer and the store
        var order = await CreateOrderAsync();
        var paymentPluginManager = new Mock<IPaymentPluginManager>();
        paymentPluginManager.Setup(manager => manager.LoadPluginBySystemNameAsync(It.IsAny<string>(), It.IsAny<Customer>(), It.IsAny<int>()))
            .ReturnsAsync((IPaymentMethod)null);
        Context.Use(paymentPluginManager.Object);

        (await Context.Create<GoPayPayAgainService>().CanPayAsync(order)).Should().BeFalse();

        paymentPluginManager.Verify(manager => manager.LoadPluginBySystemNameAsync(GoPayDefaults.SystemName,
            It.Is<Customer>(customer => customer.Id == order.CustomerId), order.StoreId));
    }

    [Test]
    public async Task PaymentUnderWayOfAnotherOrderDoesNotMatter()
    {
        await CreatePaymentAsync(await CreateOrderAsync(), GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED);

        (await CanPayAsync(order)).Should().BeTrue();
        (await Get<GoPayPayAgainService>().HasPaymentUnderWayAsync(order)).Should().BeFalse();
    }

    [TestCase(PaymentStatus.Paid)]
    [TestCase(PaymentStatus.Authorized)]
    [TestCase(PaymentStatus.PartiallyRefunded)]
    [TestCase(PaymentStatus.Refunded)]
    [TestCase(PaymentStatus.Voided)]
    public async Task OrderThatIsNotWaitingForPaymentCannotBePaid(PaymentStatus paymentStatus)
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, changed => changed.PaymentStatus = paymentStatus);

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task CancelledOrderCannotBePaid()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task DeletedOrderCannotBePaid()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, deleted => deleted.Deleted = true);

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [TestCase("Payments.CheckMoneyOrder")]
    [TestCase("")]
    [TestCase(null)]
    public async Task OrderOfAnotherPaymentMethodCannotBePaid(string paymentMethodSystemName)
    {
        var order = await CreateOrderAsync();
        order.PaymentMethodSystemName = paymentMethodSystemName;

        (await CanPayAsync(order)).Should().BeFalse();
    }

    [Test]
    public async Task MissingOrderCannotBePaid()
    {
        (await Get<GoPayPayAgainService>().CanPayAsync(null)).Should().BeFalse();
        await FluentActions.Awaiting(() => Context.Create<GoPayPaymentMethod>().CanRePostProcessPaymentAsync(null)).Should().ThrowAsync<ArgumentNullException>();
    }

    [Test]
    public async Task NopCommerceOffersRetryPaymentOnItsOrderPageByTheSameRule()
    {
        //nopCommerce loads the plugin and asks it, after its own checks and its own setting
        var paymentService = GetService<IPaymentService>();
        GetService<PaymentSettings>().AllowRePostingPayments.Should().BeTrue("the default of nopCommerce");
        var payable = await CreateOrderAsync();
        await CreatePaymentAsync(payable, GoPayDefaults.PaymentState.CANCELED);
        var waiting = await CreateOrderAsync();
        await CreatePaymentAsync(waiting, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        (await paymentService.CanRePostProcessPaymentAsync(payable)).Should().BeTrue();
        (await paymentService.CanRePostProcessPaymentAsync(waiting)).Should().BeFalse();
    }

    #endregion

    #region Continuing with the same payment

    private async Task<GoPayPayment> FindReusablePaymentAsync(Order order)
    {
        return await Get<GoPayPayAgainService>().FindReusablePaymentAsync(order);
    }

    [Test]
    public async Task UntouchedUnexpiredMatchingPaymentIsContinued()
    {
        var order = await CreateOrderAsync(123.45M);
        var payment = await CreatePaymentAsync(order);

        var reusable = await FindReusablePaymentAsync(order);

        reusable.Should().NotBeNull();
        reusable.Id.Should().Be(payment.Id);
        reusable.GatewayUrl.Should().Be(payment.GatewayUrl);
    }

    [Test]
    public async Task OrderWithoutAPaymentHasNothingToContinue()
    {
        (await FindReusablePaymentAsync(await CreateOrderAsync())).Should().BeNull();
    }

    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    [TestCase(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED)]
    [TestCase(GoPayDefaults.PaymentState.AUTHORIZED)]
    [TestCase("A_STATE_ADDED_LATER")]
    public async Task PaymentSomebodyTriedToPayIsNotContinued(string state)
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [TestCase(1, true)]
    [TestCase(54, true)]
    [TestCase(56, false)]
    [TestCase(61, false)]
    [TestCase(60 * 24, false)]
    public async Task PaymentIsContinuedOnlyWhileItLeavesTimeToPayBeforeGoPayExpiresIt(int ageInMinutes, bool continued)
    {
        //GoPay expires a payment nobody tried to pay after one hour; five minutes before that it is no longer continued
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, age: TimeSpan.FromMinutes(ageInMinutes));

        ((await FindReusablePaymentAsync(order)) is not null).Should().Be(continued);
    }

    [Test]
    public async Task OnlyTheNewestPaymentCanBeContinued()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CREATED, TimeSpan.FromMinutes(10));
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED, TimeSpan.FromMinutes(5));

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [TestCase(99.99)]
    [TestCase(100.01)]
    [TestCase(250)]
    public async Task PaymentWhoseAmountIsNoLongerTheAmountOfTheOrderIsNotContinued(decimal newOrderTotal)
    {
        var order = await CreateOrderAsync(100M);
        await CreatePaymentAsync(order);
        await ChangeOrderAsync(order, changed => changed.OrderTotal = newOrderTotal);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task AmountIsComparedTheWayANewPaymentIsComputed()
    {
        //order total multiplied by the rate of the order, rounded as nopCommerce rounds: 123.455 x 25.5 = 3148.1025 -> 3148.10
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["CZK"]);
        var order = await CreateOrderAsync(123.455M, "CZK", 25.5M);
        var payment = await CreatePaymentAsync(order);
        payment.AmountInMinorUnits.Should().Be(314810);

        (await FindReusablePaymentAsync(order)).Should().NotBeNull();

        //a change of the total too small to change the charged amount keeps the payment
        await ChangeOrderAsync(order, changed => changed.OrderTotal = 123.4549M);
        (await FindReusablePaymentAsync(order)).Should().NotBeNull();
    }

    [Test]
    public async Task AmountIsComputedByTheCurrencyServiceAndNowhereElse()
    {
        //the calculation of the charged amount exists once: whatever the currency service says the order costs
        //at the rate of the payment is compared with the payment
        var currencyService = Context.Mock<GoPayCurrencyService>(callBase: true);
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        var calculations = new List<(decimal Total, decimal Rate, string CurrencyCode)>();
        currencyService.Setup(service => service.GetAmountAsync(It.IsAny<decimal>(), It.IsAny<decimal>(), It.IsAny<string>()))
            .Callback((decimal total, decimal rate, string currencyCode) => calculations.Add((total, rate, currencyCode)))
            .ReturnsAsync((payment.AmountInMinorUnits / 100M + 0.01M, payment.AmountInMinorUnits + 1));

        //the service is built now, with the currency service of this test
        (await Context.Create<GoPayPayAgainService>().FindReusablePaymentAsync(order)).Should().BeNull("the currency service says the amount differs");

        calculations.Should().Equal((order.OrderTotal, payment.Rate, payment.CurrencyCode));
    }

    [Test]
    public async Task PaymentInACurrencyThatIsNoLongerAcceptedIsNotContinued()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentOfTheOtherEnvironmentIsNotContinued()
    {
        //the merchant switched to production while the test payment was open (EDG-6)
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ConfigureAsync(settings =>
        {
            settings.UseProduction = true;
            settings.ProductionGoId = GO_ID;
            settings.ProductionClientId = "client";
            settings.ProductionClientSecret = "secret";
        });

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentOfAnotherGoIdIsNotContinued()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ConfigureAsync(settings => settings.TestGoId = "8999999999");

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentIsNotContinuedWhenThePluginIsNoLongerConfigured()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order);
        await ConfigureAsync(settings => settings.TestClientSecret = null);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentWithoutAnAddressOnTheGatewayIsNotContinued()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, change: payment => payment.GatewayUrl = string.Empty);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentInTheFallbackCurrencyIsContinuedWhileItsAmountEqualsTheTotalAtItsOwnRate()
    {
        await SetCurrencyAsync("EUR", rate: 0.9M);
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        var order = await CreateOrderAsync(100M, "GBP", 0.75M);
        var payment = await CreatePaymentAsync(order);
        payment.Rate.Should().Be(0.9M);

        //the rate of the shop moves: the payment is still the one to continue, the rate is not compared again
        await SetCurrencyAsync("EUR", rate: 0.95M);
        (await FindReusablePaymentAsync(order))?.Id.Should().Be(payment.Id);

        //the total of the order changes: the amount of the payment is no longer right
        await ChangeOrderAsync(order, changed => changed.OrderTotal = 110M);
        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    [Test]
    public async Task PaymentInTheFallbackCurrencyIsNotContinuedWhenTheFallbackCurrencyIsNoLongerCharged()
    {
        await SetCurrencyAsync("EUR", rate: 0.9M);
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        var order = await CreateOrderAsync(100M, "GBP", 0.75M);
        await CreatePaymentAsync(order);

        //"do not offer this payment option": there is no currency to charge
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);

        (await FindReusablePaymentAsync(order)).Should().BeNull();
    }

    #endregion
}

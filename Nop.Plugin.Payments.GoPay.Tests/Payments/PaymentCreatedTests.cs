using System.Net;
using AwesomeAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Directory;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// What a created payment leaves in the shop: its record, one note hidden from the customer, the way to the gateway (PAY-1, CUR-3, ORD-4)
/// </summary>
[TestFixture]
public class PaymentCreatedTests : PaymentTest
{
    /// <summary>
    /// Gets the gateway address of the recorded answer to a created payment
    /// </summary>
    private static string GatewayUrl => CreatedPayment.Value<string>("gw_url");

    [Test]
    public async Task StoresTheRecordWritesOneHiddenNoteAndSendsTheCustomerToTheGateway()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync(orderTotal: 123.45M);
        var before = DateTime.UtcNow.AddSeconds(-1);

        var result = await StartAsync(order);

        GatewayUrl.Should().StartWith("https://gw.sandbox.gopay.com/", "the recorded answer is the sandbox's");
        result.Success.Should().BeTrue();
        result.Continued.Should().BeFalse();
        result.RedirectUrl.Should().Be(GatewayUrl);

        var record = (await GetPaymentRecordsAsync()).Should().ContainSingle().Subject;
        result.Payment.Id.Should().Be(record.Id);
        record.OrderId.Should().Be(order.Id);
        record.StoreId.Should().Be(order.StoreId);
        record.GoPayPaymentId.Should().Be(ApiFixtures.PAYMENT_ID);
        record.IsProduction.Should().BeFalse();
        record.GoId.Should().Be(GO_ID);
        record.AmountInMinorUnits.Should().Be(12345);
        record.CurrencyCode.Should().Be("USD");
        record.Rate.Should().Be(1M);
        record.OrderNumber.Should().Be($"N-{order.Id}");
        record.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        record.GatewayUrl.Should().Be(GatewayUrl);
        record.PaymentInstrument.Should().BeNull();
        record.FailReason.Should().BeNull();
        record.CreatedOnUtc.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTime.UtcNow.AddSeconds(1));
        record.LastCheckedOnUtc.Should().BeNull();

        //GoPay's answer as it came, without the payment secret
        var expected = CreatedPayment;
        expected.Remove("payment_secret").Should().BeTrue();
        JToken.DeepEquals(JObject.Parse(record.LastResponse), expected).Should().BeTrue(record.LastResponse);

        var note = (await GetService<IOrderService>().GetOrderNotesByOrderIdAsync(order.Id)).Should().ContainSingle().Subject;
        note.DisplayToCustomer.Should().BeFalse();
        note.Note.Should().Be($"Payment created at GoPay. GoPay payment ID: {ApiFixtures.PAYMENT_ID}.");

        //the order waits for the payment; nobody is alerted
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.OrderStatus.Should().Be(OrderStatus.Pending);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task NoteOfAPaymentInTheFallbackCurrencyRecordsTheCurrencyTheAmountAndTheRate()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings =>
        {
            settings.AcceptedCurrencyCodes = ["EUR"];
            settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
            settings.FallbackCurrencyCode = "EUR";
        });
        RespondCreated();
        var rate = (await GetService<ICurrencyService>().GetCurrencyByCodeAsync("EUR")).Rate;
        rate.Should().NotBe(1M);
        var amount = Math.Round(200M * rate, 2);
        var order = await CreatePaymentOrderAsync(orderTotal: 200M);

        var result = await StartAsync(order);

        result.Success.Should().BeTrue();
        result.Payment.CurrencyCode.Should().Be("EUR");
        result.Payment.AmountInMinorUnits.Should().Be(decimal.ToInt64(amount * 100));
        result.Payment.Rate.Should().Be(rate);

        var note = (await GetService<IOrderService>().GetOrderNotesByOrderIdAsync(order.Id)).Should().ContainSingle().Subject;
        note.DisplayToCustomer.Should().BeFalse();
        note.Note.Should().Be($"Payment created at GoPay in the fallback currency. GoPay payment ID: {ApiFixtures.PAYMENT_ID}. " +
            FormattableString.Invariant($"Currency: EUR, amount: {amount:0.00}, rate: {rate:0.########}."));
    }

    [Test]
    public async Task NoteIsInTheDefaultLanguageOfTheStoreAndTheDescriptionInTheLanguageOfTheCustomer()
    {
        var czech = await AddCzechLanguageAsync();
        await InstallTextsAsync();
        await ConfigureAsync();
        RespondCreated();
        var store = await AddStoreAsync("https://second.example.com/", czech.Id);
        var order = await CreatePaymentOrderAsync(storeId: store.Id);
        order.CustomerLanguageId.Should().NotBe(czech.Id);

        (await StartAsync(order)).Success.Should().BeTrue();

        (await GetOrderNotesAsync(order.Id)).Should().Equal($"Platba byla u GoPay vytvořena. ID platby GoPay: {ApiFixtures.PAYMENT_ID}.");
        SentPayment.Value<string>("order_description").Should().Be($"Payment for order number: N-{order.Id}");
    }

    [Test]
    public async Task CustomerContinuesWithThePaymentThePayAgainRulesFind()
    {
        await ConfigureAsync();
        var order = await CreatePaymentOrderAsync();
        var existing = new GoPayPayment
        {
            OrderId = order.Id,
            StoreId = order.StoreId,
            GoPayPaymentId = "300000777",
            GoId = GO_ID,
            AmountInMinorUnits = 10000,
            CurrencyCode = "USD",
            Rate = 1M,
            OrderNumber = order.CustomOrderNumber,
            State = GoPayDefaults.PaymentState.CREATED,
            GatewayUrl = "https://gate.gopay.com/gw/earlier",
            CreatedOnUtc = DateTime.UtcNow
        };
        await Get<GoPayPaymentRecordService>().InsertAsync(existing);
        Context.Mock<GoPayPayAgainService>().Setup(service => service.FindReusablePaymentAsync(It.Is<Order>(found => found.Id == order.Id))).ReturnsAsync(existing);

        var result = await StartAsync(order);

        result.Success.Should().BeTrue();
        result.Continued.Should().BeTrue();
        result.RedirectUrl.Should().Be("https://gate.gopay.com/gw/earlier");
        result.Payment.Should().BeSameAs(existing);
        Context.Http.Requests.Should().BeEmpty("GoPay is not asked for another payment");
        (await GetPaymentRecordsAsync()).Should().ContainSingle();
        (await GetOrderNotesAsync(order.Id)).Should().BeEmpty();
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task NewPaymentIsCreatedWhenThePayAgainRulesFailOrFindAPaymentWithoutAGatewayAddress()
    {
        await ConfigureAsync();
        var payAgainService = Context.Mock<GoPayPayAgainService>();
        payAgainService.SetupSequence(service => service.FindReusablePaymentAsync(It.IsAny<Order>()))
            .ThrowsAsync(new InvalidOperationException("no rules yet"))
            .ReturnsAsync(new GoPayPayment { GoPayPaymentId = "300000777" });

        RespondCreated();
        var first = await StartAsync(await CreatePaymentOrderAsync());
        first.Success.Should().BeTrue();
        first.Continued.Should().BeFalse();

        Context.Http.Respond(HttpStatusCode.Created, CreatedPayment.ToString().Replace(ApiFixtures.PAYMENT_ID, "300000002"));
        var second = await StartAsync(await CreatePaymentOrderAsync());
        second.Success.Should().BeTrue();
        second.Continued.Should().BeFalse();
        second.Payment.GoPayPaymentId.Should().Be("300000002");

        CreateRequests.Should().HaveCount(2);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    private async Task<GoPayPayment> InsertEarlierPaymentAsync(Order order, string state = GoPayDefaults.PaymentState.CREATED)
    {
        var payment = new GoPayPayment
        {
            OrderId = order.Id,
            StoreId = order.StoreId,
            GoPayPaymentId = "300000777",
            GoId = GO_ID,
            AmountInMinorUnits = 10000,
            CurrencyCode = "USD",
            Rate = 1M,
            OrderNumber = order.CustomOrderNumber,
            State = state,
            GatewayUrl = "https://gate.gopay.com/gw/earlier",
            CreatedOnUtc = DateTime.UtcNow.AddMinutes(-70)
        };
        await Get<GoPayPaymentRecordService>().InsertAsync(payment);

        return payment;
    }

    /// <summary>
    /// GoPay answers the status request of the earlier payment with a state
    /// </summary>
    private void RespondEarlierPayment(Order order, string state)
    {
        Context.Http.Respond(HttpStatusCode.OK, new JObject
        {
            ["id"] = "300000777",
            ["order_number"] = order.CustomOrderNumber,
            ["state"] = state,
            ["amount"] = 10000,
            ["currency"] = "USD"
        }.ToString());
    }

    [TestCase("PAYMENT_METHOD_CHOSEN")]
    [TestCase("PAID")]
    public async Task NoPaymentIsCreatedNextToAnEarlierOneThatIsUnderWayOrPaid(string state)
    {
        //nopCommerce's "Retry payment" button: the customer chose a bank transfer, or paid, in the meantime and no signal reached the shop
        await InstallTextsAsync();
        await ConfigureAsync();
        var order = await CreatePaymentOrderAsync();
        await InsertEarlierPaymentAsync(order);
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("token"));
        RespondEarlierPayment(order, state);

        var result = await StartAsync(order);

        result.Success.Should().BeFalse();
        result.RedirectUrl.Should().Be(GetFailedPageUrl(order.Id), "the page tells the customer how the order stands");
        CreateRequests.Should().BeEmpty();
        (await GetPaymentRecordsAsync()).Should().ContainSingle().Which.State.Should().Be(state);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task PaymentIsCreatedOnceTheEarlierOneHasExpired()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        var order = await CreatePaymentOrderAsync();
        await InsertEarlierPaymentAsync(order);
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("token"));
        RespondEarlierPayment(order, "TIMEOUTED");
        Context.Http.Respond(HttpStatusCode.Created, CreatedPayment.ToString());

        (await StartAsync(order)).Success.Should().BeTrue();

        CreateRequests.Should().ContainSingle();
    }

    [Test]
    public async Task EarlierPaymentThatWasCheckedAMomentAgoIsNotAskedAboutAgain()
    {
        //the "Pay again" button asks GoPay itself before it starts a payment
        await ConfigureAsync();
        var order = await CreatePaymentOrderAsync();
        var payment = await InsertEarlierPaymentAsync(order);
        payment.LastCheckedOnUtc = DateTime.UtcNow;
        await Get<GoPayPaymentRecordService>().UpdateAsync(payment);
        RespondCreated();

        (await StartAsync(order)).Success.Should().BeTrue();

        Context.Http.Requests.Should().HaveCount(2, "the token and the new payment");
    }

    [Test]
    public async Task CustomerStillGoesToTheGatewayWhenTheNoteCannotBeWritten()
    {
        await ConfigureAsync();
        RespondCreated();
        var order = await CreatePaymentOrderAsync();
        var orderService = new Mock<IOrderService>();
        orderService.Setup(service => service.InsertOrderNoteAsync(It.IsAny<OrderNote>())).ThrowsAsync(new InvalidOperationException("the database is busy"));
        Context.Use(orderService.Object);

        var result = await StartAsync(order);

        result.Success.Should().BeTrue();
        result.RedirectUrl.Should().Be(GatewayUrl);
        (await GetPaymentRecordsAsync()).Should().ContainSingle("the record is what later marks the order as paid");
        (await GetAlertsAsync()).Should().BeEmpty();
    }
}

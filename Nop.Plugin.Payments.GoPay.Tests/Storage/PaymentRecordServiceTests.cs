using AwesomeAssertions;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// The records of the GoPay payments created by the plugin
/// </summary>
[TestFixture]
public class PaymentRecordServiceTests : GoPayTest
{
    private static GoPayPayment NewPayment(string goPayPaymentId, int orderId = 1, string state = GoPayDefaults.PaymentState.CREATED,
        bool isProduction = false, string goId = "8123456789")
    {
        return new GoPayPayment
        {
            OrderId = orderId,
            StoreId = 1,
            GoPayPaymentId = goPayPaymentId,
            IsProduction = isProduction,
            GoId = goId,
            AmountInMinorUnits = 12345,
            CurrencyCode = "CZK",
            Rate = 23.45678901M,
            OrderNumber = orderId.ToString(),
            State = state,
            GatewayUrl = "https://gw.sandbox.gopay.com/gw/v3/abc",
            CreatedOnUtc = DateTime.UtcNow
        };
    }

    [Test]
    public async Task PaymentKeepsTheEnvironmentAndTheGoIdItWasCreatedWith()
    {
        //EDG-6: a payment is later checked with the account it was created on, whatever the settings say then
        var paymentRecordService = Get<GoPayPaymentRecordService>();
        var test = NewPayment("300000001");
        var production = NewPayment("300000002", isProduction: true, goId: "8999999999");

        await paymentRecordService.InsertAsync(test);
        await paymentRecordService.InsertAsync(production);

        var storedTest = await paymentRecordService.GetByGoPayPaymentIdAsync("300000001");
        storedTest.Id.Should().Be(test.Id);
        storedTest.IsProduction.Should().BeFalse();
        storedTest.GoId.Should().Be("8123456789");
        storedTest.AmountInMinorUnits.Should().Be(12345);
        storedTest.CurrencyCode.Should().Be("CZK");
        storedTest.Rate.Should().Be(23.45678901M);
        storedTest.GatewayUrl.Should().Be("https://gw.sandbox.gopay.com/gw/v3/abc");

        var storedProduction = await paymentRecordService.GetByIdAsync(production.Id);
        storedProduction.GoPayPaymentId.Should().Be("300000002");
        storedProduction.IsProduction.Should().BeTrue();
        storedProduction.GoId.Should().Be("8999999999");
    }

    [Test]
    public async Task UnknownPaymentIsNotFound()
    {
        var paymentRecordService = Get<GoPayPaymentRecordService>();
        await paymentRecordService.InsertAsync(NewPayment("300000001"));

        (await paymentRecordService.GetByGoPayPaymentIdAsync("300000009")).Should().BeNull();
        (await paymentRecordService.GetByGoPayPaymentIdAsync(null)).Should().BeNull();
        (await paymentRecordService.GetByGoPayPaymentIdAsync(" ")).Should().BeNull();
        (await paymentRecordService.GetByGoPayPaymentIdAsync("300000001\0")).Should().BeNull("a NUL would be an error of PostgreSQL");
        (await paymentRecordService.GetByGoPayPaymentIdAsync(new string('3', GoPayDefaults.ColumnLength.GoPayPaymentId + 1))).Should().BeNull();
        (await paymentRecordService.GetByIdAsync(0)).Should().BeNull();
        (await paymentRecordService.GetByIdAsync(987654)).Should().BeNull();
        (await paymentRecordService.GetByOrderIdAsync(987654)).Should().BeEmpty();
    }

    [Test]
    public async Task UpdateIsSeenByTheNextRead()
    {
        var paymentRecordService = Get<GoPayPaymentRecordService>();
        var payment = NewPayment("300000001");
        await paymentRecordService.InsertAsync(payment);
        var checkedOnUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        payment.State = GoPayDefaults.PaymentState.PAID;
        payment.PaymentInstrument = "PAYMENT_CARD";
        payment.LastResponse = "{\"id\":\"300000001\",\"state\":\"PAID\"}";
        payment.LastCheckedOnUtc = checkedOnUtc;
        await paymentRecordService.UpdateAsync(payment);

        //read by the same service and by another request: nothing is cached
        foreach (var service in new[] { paymentRecordService, new GoPayTestContext(ServiceProvider).Get<GoPayPaymentRecordService>() })
        {
            var stored = await service.GetByIdAsync(payment.Id);
            stored.State.Should().Be(GoPayDefaults.PaymentState.PAID);
            stored.PaymentInstrument.Should().Be("PAYMENT_CARD");
            stored.LastResponse.Should().Be("{\"id\":\"300000001\",\"state\":\"PAID\"}");
            stored.LastCheckedOnUtc.Should().Be(checkedOnUtc);
            (await service.GetByGoPayPaymentIdAsync("300000001")).State.Should().Be(GoPayDefaults.PaymentState.PAID);
        }

        //a change made by another application instance
        var changedElsewhere = await GetService<IRepository<GoPayPayment>>().Table.SingleAsync();
        changedElsewhere.State = GoPayDefaults.PaymentState.REFUNDED;
        await GetService<IRepository<GoPayPayment>>().UpdateAsync(changedElsewhere, false);
        (await paymentRecordService.GetByIdAsync(payment.Id)).State.Should().Be(GoPayDefaults.PaymentState.REFUNDED);
    }

    [Test]
    public async Task PaymentsOfAnOrderComeNewestFirst()
    {
        var paymentRecordService = Get<GoPayPaymentRecordService>();
        await paymentRecordService.InsertAsync(NewPayment("300000001", orderId: 5));
        await paymentRecordService.InsertAsync(NewPayment("300000002", orderId: 6));
        await paymentRecordService.InsertAsync(NewPayment("300000003", orderId: 5));
        await paymentRecordService.InsertAsync(NewPayment("300000004", orderId: 5));

        (await paymentRecordService.GetByOrderIdAsync(5)).Select(payment => payment.GoPayPaymentId)
            .Should().Equal("300000004", "300000003", "300000001");
        (await paymentRecordService.GetByOrderIdAsync(6)).Should().ContainSingle();
    }

    [Test]
    public async Task OpenPaymentsAreThoseThatCanStillBecomePaid()
    {
        var paymentRecordService = Get<GoPayPaymentRecordService>();
        var states = new[]
        {
            GoPayDefaults.PaymentState.CREATED,
            GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN,
            GoPayDefaults.PaymentState.PAID,
            GoPayDefaults.PaymentState.CANCELED,
            GoPayDefaults.PaymentState.TIMEOUTED,
            GoPayDefaults.PaymentState.PARTIALLY_REFUNDED,
            GoPayDefaults.PaymentState.REFUNDED,
            GoPayDefaults.PaymentState.AUTHORIZED,
            "A_STATE_GOPAY_ADDS_LATER"
        };
        for (var i = 0; i < states.Length; i++)
            await paymentRecordService.InsertAsync(NewPayment($"30000000{i}", orderId: i + 1, state: states[i]));

        (await paymentRecordService.GetOpenAsync()).Select(payment => payment.State).Should().Equal(
            GoPayDefaults.PaymentState.CREATED,
            GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN,
            GoPayDefaults.PaymentState.AUTHORIZED,
            "A_STATE_GOPAY_ADDS_LATER");
    }
}

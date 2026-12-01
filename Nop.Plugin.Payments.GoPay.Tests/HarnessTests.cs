using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Orders;
using Nop.Services.Payments;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests;

/// <summary>
/// Proves what the other integration tests rely on: nopCommerce's real order services work on the test database
/// together with the tables and the hand-built services of the plugin
/// </summary>
[TestFixture]
public class HarnessTests : GoPayTest
{
    [Test]
    public async Task NewOrderIsMarkedAsPaidByTheRealOrderProcessingService()
    {
        var order = await CreateOrderAsync(orderTotal: 123.45M);
        await Get<GoPayPaymentRecordService>().InsertAsync(new GoPayPayment
        {
            OrderId = order.Id,
            StoreId = order.StoreId,
            GoPayPaymentId = "300000001",
            GoId = "8123456789",
            AmountInMinorUnits = 12345,
            CurrencyCode = "USD",
            Rate = 1,
            OrderNumber = order.CustomOrderNumber,
            State = GoPayDefaults.PaymentState.PAID,
            CreatedOnUtc = DateTime.UtcNow
        });

        var orderProcessingService = GetService<IOrderProcessingService>();
        orderProcessingService.CanMarkOrderAsPaid(order).Should().BeTrue();
        await orderProcessingService.MarkOrderAsPaidAsync(order);

        var paidOrder = await ReloadOrderAsync(order.Id);
        paidOrder.PaymentStatus.Should().Be(PaymentStatus.Paid);
        paidOrder.PaidDateUtc.Should().NotBeNull();
        paidOrder.OrderStatus.Should().Be(OrderStatus.Complete, "nothing is to be shipped, so nopCommerce completes a paid order");
        orderProcessingService.CanMarkOrderAsPaid(paidOrder).Should().BeFalse();
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle(note => note == "Order has been marked as paid");
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);

        var payment = await Get<GoPayPaymentRecordService>().GetByGoPayPaymentIdAsync("300000001");
        payment.OrderId.Should().Be(order.Id);
        (await Get<GoPayPaymentRecordService>().GetByOrderIdAsync(order.Id)).Should().ContainSingle();
        (await Get<GoPayPaymentRecordService>().GetOpenAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task OrderPaidEmailIsQueuedOnceWhenItsTemplateIsActive()
    {
        await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_CUSTOMER_NOTIFICATION);
        try
        {
            var order = await CreateOrderAsync();

            await GetService<IOrderProcessingService>().MarkOrderAsPaidAsync(order);

            //the subject of the template is "<store>. Order #<number> paid"
            (await GetQueuedEmailsAsync()).Where(email => email.Subject.EndsWith($"Order #{order.CustomOrderNumber} paid"))
                .Should().ContainSingle();
        }
        finally
        {
            await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_CUSTOMER_NOTIFICATION, false);
        }
    }

    [Test]
    public async Task OrderOfAnotherPaymentMethodCanBeCreated()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder", customerCurrencyCode: "EUR", currencyRate: 0.86M);

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentMethodSystemName.Should().Be("Payments.CheckMoneyOrder");
        stored.CustomerCurrencyCode.Should().Be("EUR");
        stored.CurrencyRate.Should().Be(0.86M);
        stored.CustomOrderNumber.Should().Be(order.Id.ToString());
    }

    [Test]
    public async Task NopCommerceLoadsThePluginBuiltByTheTestContext()
    {
        var plugin = await GetService<IPaymentPluginManager>().LoadPluginBySystemNameAsync(GoPayDefaults.SystemName);

        plugin.Should().BeOfType<GoPayPaymentMethod>();
        plugin.PluginDescriptor.SystemName.Should().Be(GoPayDefaults.SystemName);
        GetService<IPaymentPluginManager>().IsPluginActive(plugin).Should().BeFalse("a test activates the payment method itself when it needs it active");
        (await GetService<IPaymentPluginManager>().LoadPluginBySystemNameAsync("Payments.CheckMoneyOrder")).Should().BeNull();
    }

    [Test]
    public void PluginClassesAreBuiltOncePerContextWithTheirDependencies()
    {
        Get<GoPayPaymentRecordService>().Should().BeSameAs(Get<GoPayPaymentRecordService>());
        Get<IGoPayExchangeRecorder>().Should().BeSameAs(Get<GoPayExchangeRecorder>());
        Get<GoPaySynchronizer>().Should().NotBeNull();
        Get<GoPayEventService>().Should().NotBeNull();
        Get<GoPayPaymentService>().Should().NotBeNull();
        Context.Create<GoPayPaymentMethod>().Should().NotBeNull();

        new GoPayTestContext(ServiceProvider).Get<GoPayPaymentRecordService>().Should().NotBeSameAs(Get<GoPayPaymentRecordService>());
    }

    [Test]
    public async Task PluginServiceCanBeReplacedByAMock()
    {
        var client = Context.Mock<GoPayHttpClient>();
        client.Setup(goPay => goPay.GetPaymentAsync(It.IsAny<GoPayCredentials>(), "300000001", It.IsAny<int?>()))
            .ReturnsAsync(new PaymentDetails { Id = "300000001", State = GoPayDefaults.PaymentState.PAID });

        Get<GoPayHttpClient>().Should().BeSameAs(client.Object);
        var payment = await Get<GoPayHttpClient>().GetPaymentAsync(new GoPayCredentials(false, "8123456789", "client", "secret"), "300000001");
        payment.State.Should().Be(GoPayDefaults.PaymentState.PAID);
    }

    [Test]
    public async Task GoPayClientIsBuiltOnTheStubHandler()
    {
        Context.Http.Respond(System.Net.HttpStatusCode.OK, "{\"id\":\"300000001\"}");

        var response = await Get<HttpClient>().GetAsync("https://gw.sandbox.gopay.com/gp-gw/api/4.0/payments/300000001");

        (await response.Content.ReadAsStringAsync()).Should().Contain("300000001");
        Context.Http.Requests.Should().ContainSingle(request => request.Method == "GET" && request.Uri.AbsolutePath.EndsWith("/payments/300000001"));
        Get<GoPayHttpClient>().Should().NotBeNull();
    }

    [Test]
    public async Task SettingsAreLoadedForAStoreWithTheSharedValuesBehindThem()
    {
        await SaveSettingsAsync(new GoPaySettings { TestGoId = "8123456789", TestClientId = "client", TestClientSecret = "secret", DebugLog = true });

        var settingsProvider = Get<GoPaySettingsProvider>();
        var settings = await settingsProvider.GetSettingsAsync(1);
        settings.TestGoId.Should().Be("8123456789");

        var credentials = settingsProvider.GetActiveCredentials(settings);
        credentials.IsProduction.Should().BeFalse();
        credentials.AccountKey.Should().Be("test:8123456789");
        credentials.RecordContent.Should().BeTrue();
        credentials.ToString().Should().NotContain("secret");
        settingsProvider.GetCredentials(settings, true).Should().BeNull("the production credentials are not filled in");
    }

    [Test]
    public async Task EventLogTaskRunsWithNothingConfigured()
    {
        await FluentActions.Awaiting(() => Context.Create<EventLogTask>().ExecuteAsync()).Should().NotThrowAsync();
    }
}

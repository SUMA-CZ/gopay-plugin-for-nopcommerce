using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Components.Admin;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Refunds;
using Nop.Services.Common;
using Nop.Services.Messages;
using Nop.Services.Orders;
using Nop.Web.Areas.Admin.Models.Orders;
using Nop.Web.Framework.Events;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Framework.Models;
using Nop.Web.Models.Order;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Orders;

/// <summary>
/// The order pages: the GoPay block of the admin order page with its button (ORD-7), and the status check
/// that runs when the merchant or the customer opens an order and corrects what the page shows (ORD-8)
/// </summary>
[TestFixture]
public class OrderPageTests : RefundTest
{
    private List<(string Type, string Message)> _notifications;
    private DefaultHttpContext _httpContext;

    [SetUp]
    public void SetUpPages()
    {
        _notifications = new List<(string, string)>();
        var notificationService = new Mock<INotificationService>();
        notificationService.Setup(service => service.SuccessNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => _notifications.Add(("success", message)));
        notificationService.Setup(service => service.WarningNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => _notifications.Add(("warning", message)));
        Context.Use(notificationService.Object);

        _httpContext = new DefaultHttpContext();
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(() => _httpContext);
        Context.Use(httpContextAccessor.Object);
    }

    private void RequestIs(string method, string controller, string action)
    {
        _httpContext.Request.Method = method;
        _httpContext.Request.RouteValues["controller"] = controller;
        _httpContext.Request.RouteValues["action"] = action;
    }

    private async Task OpenAsync(BaseNopModel model)
    {
        await Context.Create<EventConsumer>().HandleEventAsync(new ModelPreparedEvent<BaseNopModel>(model));
    }

    #region Block

    [Test]
    public async Task PluginShowsItsBlockOnTheAdminOrderPage()
    {
        var paymentMethod = Context.Create<GoPayPaymentMethod>();

        (await paymentMethod.GetWidgetZonesAsync()).Should().Contain(AdminWidgetZones.OrderDetailsBlock);
        paymentMethod.GetWidgetViewComponent(AdminWidgetZones.OrderDetailsBlock).Should().Be(typeof(OrderBlockViewComponent));
    }

    [Test]
    public async Task BlockListsEveryPaymentOfTheOrderWithItsRefundsAndWhatGoPayReturned()
    {
        var (order, _) = await CreatePaidOrderAsync();
        var declined = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(declined, GoPayDefaults.PaymentState.CANCELED, "PAYMENT_CARD", "Issuer declined the authorisation", true);
        await SyncAsync(SECOND_PAYMENT_ID);
        await PartiallyRefundAsync(order, 30M);
        await SettleAsync();
        await PartiallyRefundAsync(order, 20M);

        var model = await Get<GoPayAdminModelFactory>().PrepareOrderBlockModelAsync(order.Id);

        model.OrderId.Should().Be(order.Id);
        model.Payments.Select(payment => payment.GoPayPaymentId).Should().Equal(SECOND_PAYMENT_ID, PAYMENT_ID);

        var failed = model.Payments[0];
        failed.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        failed.PaymentInstrument.Should().Be("PAYMENT_CARD");
        failed.FailReason.Should().Be("Issuer declined the authorisation");
        failed.PaidTheOrder.Should().BeFalse();
        failed.Refunds.Should().BeEmpty();

        var paid = model.Payments[1];
        paid.State.Should().Be(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED);
        paid.Amount.Should().Be("100.00 USD");
        paid.PaidTheOrder.Should().BeTrue();
        paid.IsProduction.Should().BeFalse();
        paid.LastCheckedOn.Should().NotBeNull();
        paid.LastResponse.Should().Contain("\n", "the data GoPay returned are written to be read").And.Contain(PAYMENT_ID);
        paid.Refunds.Select(refund => (refund.GoPayRefundId, refund.Amount, refund.State, refund.Recorded, refund.IssuedAtGoPay)).Should().Equal(
            (REFUND_ID, "30.00 USD", GoPayDefaults.RefundState.SUCCESS, true, false),
            (SECOND_REFUND_ID, "20.00 USD", GoPayDefaults.RefundState.REQUESTED, false, false));
    }

    [Test]
    public async Task OrderWithoutAGoPayPaymentHasNoBlock()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");

        (await Get<GoPayAdminModelFactory>().PrepareOrderBlockModelAsync(order.Id)).Should().BeNull();
        (await Get<GoPayAdminModelFactory>().PrepareOrderBlockModelAsync(int.MaxValue)).Should().BeNull();
    }

    [Test]
    public async Task VendorDoesNotSeeTheBlock()
    {
        //nopCommerce keeps the payment, the totals and the notes of an order from a vendor
        var (order, _) = await CreatePaidOrderAsync();
        var component = Context.Create<OrderBlockViewComponent>();

        (await component.InvokeAsync(AdminWidgetZones.OrderDetailsBlock, new OrderModel { Id = order.Id, IsLoggedInAsVendor = true })).Should()
            .BeOfType<Microsoft.AspNetCore.Mvc.ViewComponents.ContentViewComponentResult>().Which.Content.Should().BeEmpty();
        (await component.InvokeAsync(AdminWidgetZones.OrderDetailsBlock, new OrderModel { Id = order.Id })).Should()
            .BeOfType<Microsoft.AspNetCore.Mvc.ViewComponents.ViewViewComponentResult>();
    }

    [Test]
    public async Task BlockStaysFoldedAwayForTheAdminWhoFoldedIt()
    {
        var (order, _) = await CreatePaidOrderAsync();
        var customer = await GetService<IWorkContext>().GetCurrentCustomerAsync();
        var genericAttributeService = GetService<IGenericAttributeService>();
        (await Get<GoPayAdminModelFactory>().PrepareOrderBlockModelAsync(order.Id)).HideBlock.Should().BeFalse();

        await genericAttributeService.SaveAttributeAsync(customer, GoPayDefaults.HideOrderBlockAttribute, true);
        try
        {
            (await Get<GoPayAdminModelFactory>().PrepareOrderBlockModelAsync(order.Id)).HideBlock.Should().BeTrue();
        }
        finally
        {
            await genericAttributeService.SaveAttributeAsync<string>(customer, GoPayDefaults.HideOrderBlockAttribute, null);
        }
    }

    [Test]
    public async Task ComponentRendersNothingForAnotherPageOrAnOrderWithoutAPayment()
    {
        var order = await CreateOrderAsync();
        var component = Context.Create<OrderBlockViewComponent>();

        (await component.InvokeAsync(AdminWidgetZones.OrderDetailsBlock, new object())).Should().BeOfType<Microsoft.AspNetCore.Mvc.ViewComponents.ContentViewComponentResult>()
            .Which.Content.Should().BeEmpty();
        (await component.InvokeAsync(AdminWidgetZones.OrderDetailsBlock, new OrderModel { Id = order.Id })).Should()
            .BeOfType<Microsoft.AspNetCore.Mvc.ViewComponents.ContentViewComponentResult>().Which.Content.Should().BeEmpty();
    }

    #endregion

    #region Button

    [Test]
    public async Task ButtonChecksThePaymentsThatCanStillChangeAndTellsWhatItFound()
    {
        var order = await CreateOrderAsync();
        var expired = await CreatePaymentAsync(order, state: GoPayDefaults.PaymentState.TIMEOUTED);
        var live = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(expired, GoPayDefaults.PaymentState.TIMEOUTED);
        GoPayAnswers(live, GoPayDefaults.PaymentState.PAID);

        var result = await Context.Create<GoPayController>().CheckStatus(order.Id);

        result.Should().BeOfType<JsonResult>();
        Requests.Should().ContainSingle().Which.PaymentId.Should().Be(SECOND_PAYMENT_ID);
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        _notifications.Should().Equal(("success", string.Format(Texts["Plugins.Payments.GoPay.OrderBlock.CheckStatus.Changed"], 1)));

        //again: nothing new, and the refunds of the paid payment are asked for
        _notifications.Clear();
        await Context.Create<GoPayController>().CheckStatus(order.Id);

        RefundListRequests.Should().HaveCount(2, "the button always asks for the refunds of a paid payment");
        _notifications.Should().Equal(("success", string.Format(Texts["Plugins.Payments.GoPay.OrderBlock.CheckStatus.Unchanged"], 1)));
    }

    [Test]
    public async Task ButtonTellsWhatGoPayRefusedInsteadOfAnErrorPage()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay answered HTTP 404", 404, "NOT_FOUND", "Payment not found"));

        var result = await Context.Create<GoPayController>().CheckStatus(order.Id);

        result.Should().BeOfType<JsonResult>();
        var notification = _notifications.Should().ContainSingle().Subject;
        notification.Type.Should().Be("warning");
        notification.Message.Should().Contain(PAYMENT_ID).And.Contain("HTTP 404, NOT_FOUND, Payment not found");
        await AssertUnpaidAndPayableAsync(order);
    }

    [Test]
    public async Task ButtonOfAnOrderWhosePaymentsEndedUnpaidAsksNothing()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state: GoPayDefaults.PaymentState.CANCELED);

        await Context.Create<GoPayController>().CheckStatus(order.Id);

        Requests.Should().BeEmpty();
        _notifications.Should().Equal(("warning", Texts["Plugins.Payments.GoPay.OrderBlock.CheckStatus.Nothing"]));
    }

    #endregion

    #region Order opened

    [Test]
    public async Task OpeningTheAdminOrderPageChecksThePaymentAndCorrectsWhatThePageShows()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        RequestIs("GET", "Order", "Edit");
        var items = new List<OrderItemModel> { new() { Id = 5 } };
        var shown = new OrderModel { Id = order.Id, PaymentStatus = "Pending", CanMarkOrderAsPaid = true, CanRefund = false, Items = items };
        var adminFactory = new Mock<Nop.Web.Areas.Admin.Factories.IOrderModelFactory>();
        adminFactory.Setup(factory => factory.PrepareOrderModelAsync(null, It.IsAny<Order>(), false))
            .ReturnsAsync((OrderModel _, Order current, bool _) => new OrderModel
            {
                Id = current.Id,
                PaymentStatus = current.PaymentStatus.ToString(),
                CanMarkOrderAsPaid = false,
                CanRefund = true,
                CaptureTransactionId = current.CaptureTransactionId,
                Items = new List<OrderItemModel>()
            });
        Context.Use(adminFactory.Object);

        await OpenAsync(shown);

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        shown.PaymentStatus.Should().Be("Paid");
        shown.CanMarkOrderAsPaid.Should().BeFalse();
        shown.CanRefund.Should().BeTrue();
        shown.CaptureTransactionId.Should().Be(PAYMENT_ID);
        shown.Items.Should().BeSameAs(items, "only the plain values of the page are corrected");
    }

    [Test]
    public async Task OpeningTheCustomerOrderPageChecksThePaymentAndCorrectsWhatThePageShows()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        RequestIs("GET", "Order", "Details");
        var shown = new OrderDetailsModel { Id = order.Id, PaymentMethodStatus = "Pending", CanRePostProcessPayment = true };
        var publicFactory = new Mock<Nop.Web.Factories.IOrderModelFactory>();
        publicFactory.Setup(factory => factory.PrepareOrderDetailsModelAsync(It.IsAny<Order>()))
            .ReturnsAsync((Order current) => new OrderDetailsModel { Id = current.Id, PaymentMethodStatus = current.PaymentStatus.ToString(), CanRePostProcessPayment = false });
        Context.Use(publicFactory.Object);

        await OpenAsync(shown);

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        shown.PaymentMethodStatus.Should().Be("Paid");
        shown.CanRePostProcessPayment.Should().BeFalse();
    }

    [Test]
    public async Task PageIsLeftAsItIsWhenTheCheckChangesNothing()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CREATED);
        RequestIs("GET", "Order", "Edit");
        Context.Use(new Mock<Nop.Web.Areas.Admin.Factories.IOrderModelFactory>(MockBehavior.Strict).Object);
        var shown = new OrderModel { Id = order.Id, PaymentStatus = "Pending" };

        await OpenAsync(shown);

        Requests.Should().ContainSingle();
        shown.PaymentStatus.Should().Be("Pending");
    }

    [TestCase("POST", "Order", "Edit")]
    [TestCase("GET", "Order", "PartiallyRefundOrderPopup")]
    [TestCase("GET", "Customer", "Edit")]
    public async Task OtherRequestsThatPrepareAnOrderModelDoNotAskGoPay(string method, string controller, string action)
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        RequestIs(method, controller, action);

        await OpenAsync(new OrderModel { Id = order.Id });
        await OpenAsync(new OrderDetailsModel { Id = order.Id });

        Requests.Should().BeEmpty();
        await AssertUnpaidAndPayableAsync(order);
    }

    [Test]
    public async Task OtherModelsAndRequestsWithoutAPageAreIgnored()
    {
        RequestIs("GET", "Order", "Edit");
        await OpenAsync(new ConfigurationModel());
        await OpenAsync(new OrderModel { Id = int.MaxValue });
        _httpContext = null;
        await OpenAsync(new OrderModel { Id = 1 });
        await Context.Create<EventConsumer>().HandleEventAsync((ModelPreparedEvent<BaseNopModel>)null);

        Requests.Should().BeEmpty();
    }

    [Test]
    public async Task FailureOfTheCheckNeverStopsThePage()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        RequestIs("GET", "Order", "Details");
        Context.Mock<GoPayOrderOpenedService>().Setup(service => service.CheckAsync(It.IsAny<Order>())).ThrowsAsync(new InvalidOperationException("the database is away"));

        await FluentActions.Awaiting(() => OpenAsync(new OrderDetailsModel { Id = order.Id })).Should().NotThrowAsync();

        LogEntries.Should().Contain(entry => entry.Level == "Warning" && entry.Message.Contains("the database is away"));
    }

    #endregion

    #region Refund notice

    [TestCase("GET")]
    [TestCase("POST")]
    public async Task AcceptedPartialRefundIsToldOnTheOrderPageAfterTheWindowCloses(string refreshMethod)
    {
        var (order, _) = await CreatePaidOrderAsync();
        var orderProcessingService = GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context);
        Context.Use(new Mock<Nop.Web.Areas.Admin.Factories.IOrderModelFactory>(MockBehavior.Strict).Object);

        //the "Partial refund" window posts the amount and renders nopCommerce's notifications itself before it closes
        RequestIs("POST", "Order", "PartiallyRefundOrderPopup");
        (await orderProcessingService.PartiallyRefundAsync(await ReloadOrderAsync(order.Id), 30M)).Should().BeEmpty();
        await OpenAsync(new OrderModel { Id = order.Id });
        _notifications.Should().BeEmpty();

        //then it refreshes the order page behind it, with a GET and a POST of the page at the same time
        RequestIs(refreshMethod, "Order", "Edit");
        await OpenAsync(new OrderModel { Id = order.Id });
        _notifications.Should().Equal(("success", string.Format(Texts["Plugins.Payments.GoPay.Refund.Accepted"], "30.00 USD", REFUND_ID)));

        await OpenAsync(new OrderModel { Id = order.Id });
        _notifications.Should().ContainSingle("a notice is shown once");
    }

    [Test]
    public async Task NoticeIsShownOnThePageOfItsOrderOnly()
    {
        var (order, _) = await CreatePaidOrderAsync();
        var (other, otherPayment) = await CreateOrderWithPaymentAsync(SECOND_PAYMENT_ID);
        GoPayAnswers(otherPayment, GoPayDefaults.PaymentState.CREATED);
        RequestIs("POST", "Order", "Edit");
        (await GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context).RefundAsync(await ReloadOrderAsync(order.Id))).Should().BeEmpty();

        RequestIs("GET", "Order", "Edit");
        await OpenAsync(new OrderModel { Id = other.Id });
        _notifications.Should().BeEmpty();

        await OpenAsync(new OrderModel { Id = order.Id });
        _notifications.Should().Equal(("success", string.Format(Texts["Plugins.Payments.GoPay.Refund.Accepted"], "100.00 USD", REFUND_ID)));
    }

    [Test]
    public async Task RefusedRequestIsAnErrorOfNopCommerceAndLeavesNoNotice()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay answered HTTP 403", 403, "FORBIDDEN", "Operation not allowed");

        var errors = await GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context).RefundAsync(await ReloadOrderAsync(order.Id));

        errors.Should().ContainSingle();
        Get<GoPayRefundNoticeService>().Peek(order.Id).Should().BeEmpty();
    }

    [Test]
    public void OutsideARequestNoNoticeIsKept()
    {
        _httpContext = null;
        var noticeService = Get<GoPayRefundNoticeService>();

        noticeService.Add(1, "kept");
        noticeService.Show(1);

        noticeService.Peek(1).Should().BeEmpty();
        _notifications.Should().BeEmpty();
    }

    #endregion
}

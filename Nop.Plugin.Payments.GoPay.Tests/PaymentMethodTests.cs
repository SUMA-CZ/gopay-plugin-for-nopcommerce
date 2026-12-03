using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Payments;
using Nop.Web.Framework.Infrastructure;
using Nop.Web.Framework.Mvc.Routing;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests;

/// <summary>
/// The payment method class: what it declares to nopCommerce and that the step after placing the order never throws
/// </summary>
[TestFixture]
public class PaymentMethodTests : GoPayTest
{
    private const string FAILED_PAGE_URL = "/en/gopay/payment-failed/7";

    private DefaultHttpContext _httpContext;
    private Mock<GoPayPaymentService> _paymentService;
    private Mock<INopUrlHelper> _urlHelper;

    [SetUp]
    public void SetUp()
    {
        _httpContext = new DefaultHttpContext();
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(_httpContext);
        Context.Use(httpContextAccessor.Object);

        _urlHelper = new Mock<INopUrlHelper>();
        _urlHelper.Setup(helper => helper.RouteUrl(GoPayDefaults.Route.PaymentFailed, It.IsAny<object>(), null, null, null)).Returns(FAILED_PAGE_URL);
        Context.Use(_urlHelper.Object);

        _paymentService = Context.Mock<GoPayPaymentService>();
    }

    private static PostProcessPaymentRequest NewRequest()
    {
        return new PostProcessPaymentRequest { Order = new Order { Id = 7, CustomOrderNumber = "7" } };
    }

    [Test]
    public void DeclaresARedirectionMethodWithRefundsAndWithoutRecurringPayments()
    {
        var paymentMethod = Context.Create<GoPayPaymentMethod>();

        paymentMethod.PaymentMethodType.Should().Be(PaymentMethodType.Redirection);
        paymentMethod.SkipPaymentInfo.Should().BeTrue();
        paymentMethod.RecurringPaymentType.Should().Be(RecurringPaymentType.NotSupported);
        paymentMethod.SupportRefund.Should().BeTrue();
        paymentMethod.SupportPartiallyRefund.Should().BeTrue();
        paymentMethod.SupportCapture.Should().BeFalse();
        paymentMethod.SupportVoid.Should().BeFalse();
        paymentMethod.HideInWidgetList.Should().BeTrue();
    }

    [Test]
    public async Task ShowsItsNoticeInThePaymentBoxOfTheOrderSummary()
    {
        var paymentMethod = Context.Create<GoPayPaymentMethod>();

        (await paymentMethod.GetWidgetZonesAsync()).Should().Contain(PublicWidgetZones.OrderSummaryPaymentMethodInfo);
        paymentMethod.GetWidgetViewComponent(PublicWidgetZones.OrderSummaryPaymentMethodInfo).Should().NotBeNull();
        paymentMethod.GetPublicViewComponent().Should().NotBeNull();
    }

    [Test]
    public async Task IsHiddenWhileNothingIsConfigured()
    {
        (await Context.Create<GoPayPaymentMethod>().HidePaymentMethodAsync(new List<ShoppingCartItem>())).Should().BeTrue();
    }

    [Test]
    public async Task OrderThatCouldNotBePaidIsNotPlaced()
    {
        //nopCommerce asked whether the option is offered when it listed the options; since then the customer can have changed the currency
        var checkoutService = Context.Mock<GoPayCheckoutService>();
        checkoutService.Setup(service => service.HidePaymentMethodAsync(It.IsAny<IList<ShoppingCartItem>>())).ReturnsAsync(true);
        checkoutService.Setup(service => service.GetNotAvailableTextAsync()).ReturnsAsync("not available");

        var result = await Context.Create<GoPayPaymentMethod>().ProcessPaymentAsync(new ProcessPaymentRequest());

        result.Success.Should().BeFalse();
        result.Errors.Should().Equal("not available");
    }

    [Test]
    public async Task OrderIsPlacedAsUnpaid()
    {
        Context.Mock<GoPayCheckoutService>().Setup(service => service.HidePaymentMethodAsync(It.IsAny<IList<ShoppingCartItem>>())).ReturnsAsync(false);

        var result = await Context.Create<GoPayPaymentMethod>().ProcessPaymentAsync(new ProcessPaymentRequest());

        result.Success.Should().BeTrue();
        result.NewPaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    [Test]
    public async Task PostProcessPaymentSendsTheCustomerWhereThePaymentServiceSays()
    {
        _paymentService.Setup(service => service.StartAsync(It.IsAny<Order>()))
            .ReturnsAsync(new GoPayStartResult { Success = true, RedirectUrl = "https://gw.sandbox.gopay.com/gw/v3/abc" });

        await Context.Create<GoPayPaymentMethod>().PostProcessPaymentAsync(NewRequest());

        _httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        _httpContext.Response.Headers.Location.ToString().Should().Be("https://gw.sandbox.gopay.com/gw/v3/abc");
    }

    [Test]
    public async Task PostProcessPaymentDoesNotThrowAndLeadsToThePaymentFailedPageWhenThePaymentServiceThrows()
    {
        _paymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ThrowsAsync(new InvalidOperationException("GoPay is down"));

        await FluentActions.Awaiting(() => Context.Create<GoPayPaymentMethod>().PostProcessPaymentAsync(NewRequest())).Should().NotThrowAsync();

        _httpContext.Response.StatusCode.Should().Be(StatusCodes.Status302Found);
        _httpContext.Response.Headers.Location.ToString().Should().Be(FAILED_PAGE_URL);
    }

    [Test]
    public async Task PostProcessPaymentLeadsToThePaymentFailedPageWhenThePaymentServiceGivesNoAddress()
    {
        _paymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ReturnsAsync((GoPayStartResult)null);

        await Context.Create<GoPayPaymentMethod>().PostProcessPaymentAsync(NewRequest());

        _httpContext.Response.Headers.Location.ToString().Should().Be(FAILED_PAGE_URL);
    }

    [Test]
    public async Task PostProcessPaymentDoesNotThrowEvenWhenNothingWorks()
    {
        _paymentService.Setup(service => service.StartAsync(It.IsAny<Order>())).ThrowsAsync(new InvalidOperationException("GoPay is down"));
        _urlHelper.Setup(helper => helper.RouteUrl(It.IsAny<string>(), It.IsAny<object>(), null, null, null)).Throws(new InvalidOperationException("no routes"));

        await FluentActions.Awaiting(() => Context.Create<GoPayPaymentMethod>().PostProcessPaymentAsync(NewRequest())).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => Context.Create<GoPayPaymentMethod>().PostProcessPaymentAsync(new PostProcessPaymentRequest())).Should().NotThrowAsync();
    }
}

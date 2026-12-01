using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Core.Domain;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Stores;
using Nop.Core.Http;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Checkout;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Orders;
using Nop.Services.Security;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// Base class of the tests of the pages the customer sees. The status check (GoPaySynchronizer) and the creation of payments
/// (GoPayPaymentService) are the work of other parts of the plugin and are replaced here by stand-ins that follow their contracts;
/// orders, payment records, settings, currencies and the rules for paying again are real.
/// The visitor is the customer of the orders the tests create, unless a test says otherwise
/// </summary>
public abstract class PublicTest : CheckoutTest
{
    protected const string RESULT_VIEW = "~/Plugins/Payments.GoPay/Views/Public/PaymentResult.cshtml";
    protected const string NEW_GATEWAY_URL = "https://gw.sandbox.gopay.com/gw/v3/new-payment";

    private int _lastPaymentNumber;

    /// <summary>
    /// Gets the stand-in of the status check; it answers "unknown payment" until a test says what GoPay reports
    /// </summary>
    protected Mock<GoPaySynchronizer> Synchronizer { get; private set; }

    /// <summary>
    /// Gets the stand-in of the service that creates payments
    /// </summary>
    protected Mock<GoPayPaymentService> PaymentService { get; private set; }

    /// <summary>
    /// Gets the status checks that were asked for, in their order
    /// </summary>
    protected List<(string GoPayPaymentId, string Source)> StatusChecks { get; private set; }

    [OneTimeSetUp]
    public async Task InstallPageTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().InstallAsync();
    }

    [OneTimeTearDown]
    public async Task UninstallPageTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().UninstallAsync();
    }

    [SetUp]
    public async Task PublicSetUpAsync()
    {
        _lastPaymentNumber = 0;
        StatusChecks = new List<(string GoPayPaymentId, string Source)>();

        Synchronizer = Context.Mock<GoPaySynchronizer>();
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Callback((string goPayPaymentId, string source) => StatusChecks.Add((goPayPaymentId, source)))
            .ReturnsAsync(new GoPaySyncResult { Outcome = GoPaySyncOutcome.UnknownPayment });

        PaymentService = Context.Mock<GoPayPaymentService>();
        PaymentService.Setup(service => service.StartAsync(It.IsAny<Order>()))
            .ReturnsAsync(new GoPayStartResult { Success = true, RedirectUrl = NEW_GATEWAY_URL });

        //the test environment with USD accepted: an order in USD is charged in USD
        await ConfigureAsync();
    }

    #region Orders and payments

    /// <summary>
    /// Change an order in the shop
    /// </summary>
    protected static async Task ChangeOrderAsync(Order order, Action<Order> change)
    {
        var orderService = GetService<IOrderService>();
        var stored = await orderService.GetOrderByIdAsync(order.Id);
        change(stored);
        await orderService.UpdateOrderAsync(stored);
        change(order);
    }

    /// <summary>
    /// Get a customer of the shop who is not the visitor
    /// </summary>
    protected static async Task<Customer> GetOtherCustomerAsync()
    {
        var visitor = await GetCustomerAsync();

        return await GetService<IRepository<Customer>>().Table
            .FirstAsync(customer => customer.Id != visitor.Id && !customer.Deleted && !customer.IsSystemAccount);
    }

    /// <summary>
    /// Store the record of a GoPay payment of an order, as the creation of a payment does:
    /// with the amount, the currency and the rate that are charged for the order at this moment
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="state">State of the payment the shop has stored</param>
    /// <param name="age">How long ago the payment was created</param>
    /// <param name="change">Changes of the record before it is stored</param>
    protected async Task<GoPayPayment> CreatePaymentAsync(Order order, string state = GoPayDefaults.PaymentState.CREATED,
        TimeSpan? age = null, Action<GoPayPayment> change = null)
    {
        var settings = await Get<GoPaySettingsProvider>().GetSettingsAsync(order.StoreId);
        var charge = await Get<GoPayCurrencyService>().GetOrderChargeAsync(order, settings);
        charge.Should().NotBeNull("the test needs a currency to charge");

        var number = ++_lastPaymentNumber;
        var payment = new GoPayPayment
        {
            OrderId = order.Id,
            StoreId = order.StoreId,
            GoPayPaymentId = $"30{order.Id:D5}{number:D3}",
            IsProduction = settings.UseProduction,
            GoId = settings.UseProduction ? settings.ProductionGoId : settings.TestGoId,
            AmountInMinorUnits = charge.AmountInMinorUnits,
            CurrencyCode = charge.CurrencyCode,
            Rate = charge.Rate,
            OrderNumber = order.CustomOrderNumber,
            State = state,
            GatewayUrl = $"https://gw.sandbox.gopay.com/gw/v3/order-{order.Id}-payment-{number}",
            CreatedOnUtc = DateTime.UtcNow - (age ?? TimeSpan.FromMinutes(1))
        };
        change?.Invoke(payment);
        await Get<GoPayPaymentRecordService>().InsertAsync(payment);

        return payment;
    }

    /// <summary>
    /// Say what the status check of a payment finds, and let the stand-in do what the status check does by its contract:
    /// when GoPay answered and the answer was accepted, the state is stored on the record and a paid payment makes the order paid
    /// (a cancelled order stays as it is). The result carries the record and the order as they are after the check
    /// </summary>
    /// <param name="payment">Record of the payment</param>
    /// <param name="state">State GoPay reports</param>
    /// <param name="chargeFailed">Whether GoPay reports a failed attempt to pay</param>
    /// <param name="outcome">How the status check ends</param>
    protected void GoPayReports(GoPayPayment payment, string state, bool chargeFailed = false, GoPaySyncOutcome outcome = GoPaySyncOutcome.Synchronized)
    {
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .Returns(async (string goPayPaymentId, string source) =>
            {
                StatusChecks.Add((goPayPaymentId, source));

                var paymentRecordService = Get<GoPayPaymentRecordService>();
                var orderService = GetService<IOrderService>();
                var record = await paymentRecordService.GetByGoPayPaymentIdAsync(goPayPaymentId);
                var order = await orderService.GetOrderByIdAsync(record.OrderId);
                if (outcome == GoPaySyncOutcome.Synchronized)
                {
                    if (!string.IsNullOrEmpty(state))
                        record.State = state;
                    record.LastCheckedOnUtc = DateTime.UtcNow;
                    await paymentRecordService.UpdateAsync(record);

                    if (state == GoPayDefaults.PaymentState.PAID && order.OrderStatus != OrderStatus.Cancelled)
                    {
                        order.PaymentStatus = PaymentStatus.Paid;
                        await orderService.UpdateOrderAsync(order);
                    }
                }

                return new GoPaySyncResult
                {
                    Outcome = outcome,
                    Payment = record,
                    Order = order,
                    State = outcome == GoPaySyncOutcome.NotChecked ? null : state,
                    ChargeFailed = outcome != GoPaySyncOutcome.NotChecked && chargeFailed
                };
            });
    }

    /// <summary>
    /// GoPay reports a payment as paid while another request holds the right to mark its order as paid and is not seen to finish:
    /// the status check stores the state "paid", leaves the order as it is and ends as not made
    /// </summary>
    protected void GoPayReportsPaidWhileAnotherRequestIsMarkingTheOrder(GoPayPayment payment)
    {
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .Returns(async (string goPayPaymentId, string source) =>
            {
                StatusChecks.Add((goPayPaymentId, source));

                var paymentRecordService = Get<GoPayPaymentRecordService>();
                var record = await paymentRecordService.GetByGoPayPaymentIdAsync(goPayPaymentId);
                record.State = GoPayDefaults.PaymentState.PAID;
                record.LastCheckedOnUtc = DateTime.UtcNow;
                await paymentRecordService.UpdateAsync(record);

                return new GoPaySyncResult
                {
                    Outcome = GoPaySyncOutcome.NotChecked,
                    Failure = GoPaySyncFailure.EffectInProgress,
                    Payment = record,
                    Order = await GetService<IOrderService>().GetOrderByIdAsync(record.OrderId),
                    State = GoPayDefaults.PaymentState.PAID
                };
            });
    }

    /// <summary>
    /// GoPay cannot be asked about a payment (unreachable, credentials rejected or no longer stored)
    /// </summary>
    protected void GoPayCannotBeAsked(GoPayPayment payment)
    {
        GoPayReports(payment, null, outcome: GoPaySyncOutcome.NotChecked);
    }

    #endregion

    #region Visitor

    /// <summary>
    /// Let the visitor browse another store than the one the orders of the tests are placed in.
    /// Call it before the controller is created
    /// </summary>
    protected void VisitAnotherStore()
    {
        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(context => context.GetCurrentStoreAsync()).ReturnsAsync(new Store { Id = int.MaxValue, Name = "Another store" });
        Context.Use(storeContext.Object);
    }

    /// <summary>
    /// Close the store; the visitor has or has not the permission to enter a closed store.
    /// Call it before the controller is created
    /// </summary>
    protected void CloseStore(bool visitorMayEnter = false)
    {
        Context.Use(new StoreInformationSettings { StoreClosed = true });

        var permissionService = new Mock<IPermissionService>();
        permissionService.Setup(service => service.AuthorizeAsync(StandardPermission.PublicStore.ACCESS_CLOSED_STORE)).ReturnsAsync(visitorMayEnter);
        Context.Use(permissionService.Object);
    }

    /// <summary>
    /// The browser comes back from the gateway
    /// </summary>
    protected async Task<IActionResult> ReturnAsync(string goPayPaymentId)
    {
        return await Context.Create<GoPayPublicController>().Return(goPayPaymentId);
    }

    /// <summary>
    /// The visitor opens the "payment failed" page of an order
    /// </summary>
    protected async Task<IActionResult> OpenPaymentFailedAsync(int orderId)
    {
        return await Context.Create<GoPayPublicController>().PaymentFailed(orderId);
    }

    /// <summary>
    /// The visitor presses the button that starts paying an order again
    /// </summary>
    protected async Task<IActionResult> PayAgainAsync(int orderId)
    {
        return await Context.Create<GoPayPublicController>().PayAgain(orderId);
    }

    #endregion

    #region Results

    /// <summary>
    /// Check that the result is a result page with its own texts and get its model
    /// </summary>
    protected static PaymentResultModel ShouldBePage(IActionResult result, PaymentResultPage page)
    {
        var view = result.Should().BeOfType<ViewResult>().Subject;
        view.ViewName.Should().Be(RESULT_VIEW);

        var model = view.Model.Should().BeOfType<PaymentResultModel>().Subject;
        model.Page.Should().Be(page);
        model.Title.Should().Be(GetText($"Plugins.Payments.GoPay.Pages.{page}.Title"));
        model.Text.Should().Be(GetText($"Plugins.Payments.GoPay.Pages.{page}.Text"));

        return model;
    }

    /// <summary>
    /// Check that the page shows the order number and the link to the order
    /// </summary>
    protected static void ShouldShowOrder(PaymentResultModel model, Order order)
    {
        model.ShowOrder.Should().BeTrue();
        model.OrderId.Should().Be(order.Id);
        model.CustomOrderNumber.Should().Be(order.CustomOrderNumber);
    }

    /// <summary>
    /// Check that the page says nothing about any order and offers nothing to pay
    /// </summary>
    protected static void ShouldSayNothingAboutTheOrder(PaymentResultModel model)
    {
        model.ShowOrder.Should().BeFalse();
        model.OrderId.Should().Be(0);
        model.CustomOrderNumber.Should().BeNull();
        model.CanPayAgain.Should().BeFalse();
        model.PayAgainText.Should().BeNull();
    }

    /// <summary>
    /// Check that the page has the button that starts paying again, with the passed text, or that it has none
    /// </summary>
    protected static void ShouldOfferPayingAgain(PaymentResultModel model, string textName)
    {
        if (textName is null)
        {
            model.CanPayAgain.Should().BeFalse();
            model.PayAgainText.Should().BeNull();

            return;
        }

        model.CanPayAgain.Should().BeTrue();
        model.PayAgainText.Should().Be(GetText($"Plugins.Payments.GoPay.Pages.{textName}"));
    }

    /// <summary>
    /// Check that the result sends the visitor to a route, for an order when one is passed
    /// </summary>
    protected static void ShouldBeRedirectToRoute(IActionResult result, string routeName, int? orderId = null)
    {
        var redirect = result.Should().BeOfType<RedirectToRouteResult>().Subject;
        redirect.RouteName.Should().Be(routeName);
        if (orderId.HasValue)
            redirect.RouteValues["orderId"].Should().Be(orderId.Value);
        else
            (redirect.RouteValues?.Count ?? 0).Should().Be(0);
    }

    /// <summary>
    /// Check that the result sends the visitor to the home page
    /// </summary>
    protected static void ShouldBeHomePage(IActionResult result)
    {
        ShouldBeRedirectToRoute(result, NopRouteNames.General.HOMEPAGE);
    }

    /// <summary>
    /// Check that the result sends the visitor to nopCommerce's "order completed" page of an order
    /// </summary>
    protected static void ShouldBeOrderCompletedPage(IActionResult result, Order order)
    {
        ShouldBeRedirectToRoute(result, NopRouteNames.Standard.CHECKOUT_COMPLETED, order.Id);
    }

    /// <summary>
    /// Check that the result sends the visitor to an address outside the shop
    /// </summary>
    protected static void ShouldBeRedirectTo(IActionResult result, string url)
    {
        result.Should().BeOfType<RedirectResult>().Which.Url.Should().Be(url);
    }

    #endregion
}

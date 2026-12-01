using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Http;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Plugin.Payments.GoPay.Tests.Sync;
using Nop.Services.Authentication;
using Nop.Services.Catalog;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Payments;
using Nop.Web.Framework;
using Nop.Tests;
using Nop.Web.Framework.Mvc.Routing;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.EndToEnd;

/// <summary>
/// Base class of the tests that run the parts of the plugin together: every service, controller and the schedule task
/// is the real one, built as for a request of its own; nopCommerce places the order and marks it as paid.
/// Only GoPay's server is replaced, by <see cref="FakeGoPay"/> with the recorded answers.
/// The plugin is configured for the test environment with USD accepted, GoPay has accepted the credentials (as after saving
/// the configuration page), the plugin is an active payment method and its texts are installed
/// </summary>
public abstract class EndToEndTest : GoPayTest
{
    protected const string GO_ID = ApiFixtures.GO_ID;
    protected const string RESULT_VIEW = "~/Plugins/Payments.GoPay/Views/Public/PaymentResult.cshtml";
    protected const string MARKED_AS_PAID_NOTE = "Order has been marked as paid";

    private readonly List<Product> _products = new();
    private Address _billingAddress;
    private int? _originalBillingAddressId;
    private GoPayTokenCache _tokenCache;

    /// <summary>
    /// Gets GoPay's server of the test
    /// </summary>
    protected FakeGoPay GoPay { get; private set; }

    [OneTimeSetUp]
    public async Task InstallTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().InstallAsync();
    }

    [OneTimeTearDown]
    public async Task UninstallTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().UninstallAsync();
    }

    [SetUp]
    public async Task EndToEndSetUpAsync()
    {
        GoPay = new FakeGoPay();
        _tokenCache = new GoPayTokenCache();
        FastSynchronizer.WaitTime = FastSynchronizer.DefaultWaitTime;
        await GetService<ILogger>().ClearLogAsync();

        //what the merchant did: credentials saved (GoPay accepted them), a currency ticked, the payment method activated
        await SaveSettingsAsync(new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = ApiFixtures.CLIENT_ID,
            TestClientSecret = ApiFixtures.CLIENT_SECRET,
            AcceptedCurrencyCodes = ["USD"]
        });
        await NewRequest().Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);

        var paymentSettings = GetService<PaymentSettings>();
        if (!paymentSettings.ActivePaymentMethodSystemNames.Contains(GoPayDefaults.SystemName))
        {
            paymentSettings.ActivePaymentMethodSystemNames.Add(GoPayDefaults.SystemName);
            await GetService<ISettingService>().SaveSettingAsync(paymentSettings);
        }

        //the customer has a billing address of their own
        var customerService = GetService<ICustomerService>();
        var customer = await GetCustomerAsync();
        _originalBillingAddressId = customer.BillingAddressId;
        _billingAddress = new Address
        {
            FirstName = "Jana",
            LastName = "Nováková",
            Email = "jana.novakova@example.com",
            CountryId = (await GetService<ICountryService>().GetCountryByTwoLetterIsoCodeAsync("CZ")).Id,
            City = "Praha",
            Address1 = "Dlouhá 12",
            ZipPostalCode = "110 00",
            PhoneNumber = "+420 777 123 456",
            CreatedOnUtc = DateTime.UtcNow
        };
        await GetService<IAddressService>().InsertAddressAsync(_billingAddress);
        await customerService.InsertCustomerAddressAsync(customer, _billingAddress);
        customer.BillingAddressId = _billingAddress.Id;
        await customerService.UpdateCustomerAsync(customer);

        //the request nopCommerce itself builds the payment method for (checkout, "retry payment") talks to the same GoPay
        Prepare(Context);
    }

    [TearDown]
    public async Task EndToEndTearDownAsync()
    {
        var customerService = GetService<ICustomerService>();
        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();

        var shoppingCartService = GetService<IShoppingCartService>();
        foreach (var item in await shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id))
            await shoppingCartService.DeleteShoppingCartItemAsync(item);
        foreach (var product in _products)
            await GetService<IProductService>().DeleteProductAsync(product);
        _products.Clear();

        customer.BillingAddressId = _originalBillingAddressId;
        await customerService.UpdateCustomerAsync(customer);
        await customerService.RemoveCustomerAddressAsync(customer, _billingAddress);

        var paymentSettings = GetService<PaymentSettings>();
        if (paymentSettings.ActivePaymentMethodSystemNames.Remove(GoPayDefaults.SystemName))
            await GetService<ISettingService>().SaveSettingAsync(paymentSettings);
    }

    #region Requests

    /// <summary>
    /// Give a context what every request of the shop has: the GoPay client on GoPay's server of the test, the token cache
    /// of the application, addresses of the plugin's routes and a response of its own.
    /// The status check waits only a moment for another request (the real wait is seconds); nothing else differs from the plugin
    /// </summary>
    private GoPayTestContext Prepare(GoPayTestContext context)
    {
        var urlHelper = new Mock<INopUrlHelper>();
        urlHelper.Setup(helper => helper.RouteUrl(GoPayDefaults.Route.PaymentFailed, It.IsAny<object>(), null, null, null))
            .Returns((string _, object values, string _, string _, string _) => GetFailedPageUrl((int)values.GetType().GetProperty("orderId").GetValue(values)));

        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(new DefaultHttpContext());

        context
            .Use(new HttpClient(GoPay, false))
            .Use(_tokenCache)
            .Use(urlHelper.Object)
            .Use(httpContextAccessor.Object);

        return context.Use<GoPaySynchronizer>(context.Create<FastSynchronizer>());
    }

    /// <summary>
    /// Build the services of a new request of the customer's browser
    /// </summary>
    protected GoPayTestContext NewRequest()
    {
        return Prepare(new GoPayTestContext(ServiceProvider));
    }

    /// <summary>
    /// Build the services of a new request that comes without a customer: GoPay's notification, a run of a schedule task.
    /// It has a work context of its own, as every request has; the customer's requests keep theirs
    /// </summary>
    protected GoPayTestContext NewServerRequest(HttpContext httpContext = null)
    {
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(httpContext ?? new DefaultHttpContext());
        var workContext = ActivatorUtilities.CreateInstance<WebWorkContext>(ServiceProvider, new Mock<IAuthenticationService>().Object, httpContextAccessor.Object);

        return Prepare(new GoPayTestContext(ServiceProvider).Use<IWorkContext>(workContext));
    }

    /// <summary>
    /// Get the address of the "payment failed" page of an order, as the tests have it
    /// </summary>
    protected static string GetFailedPageUrl(int orderId)
    {
        return $"/en/gopay/payment-failed/{orderId}";
    }

    #endregion

    #region The customer

    protected static async Task<Customer> GetCustomerAsync()
    {
        return await GetService<ICustomerService>().GetCustomerByEmailAsync(NopTestsDefaults.AdminEmail);
    }

    /// <summary>
    /// Put one product into the cart of the customer; nothing is shipped
    /// </summary>
    protected async Task<IList<ShoppingCartItem>> CreateCartAsync(decimal price)
    {
        var product = new Product
        {
            Name = "End-to-end test product",
            ProductType = ProductType.SimpleProduct,
            Price = price,
            Published = true,
            VisibleIndividually = true,
            OrderMinimumQuantity = 1,
            OrderMaximumQuantity = 10000,
            ManageInventoryMethod = ManageInventoryMethod.DontManageStock,
            CreatedOnUtc = DateTime.UtcNow,
            UpdatedOnUtc = DateTime.UtcNow
        };
        await GetService<IProductService>().InsertProductAsync(product);
        _products.Add(product);

        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();
        var shoppingCartService = GetService<IShoppingCartService>();
        (await shoppingCartService.AddToCartAsync(customer, product, ShoppingCartType.ShoppingCart, store.Id, quantity: 1)).Should().BeEmpty();

        return await shoppingCartService.GetShoppingCartAsync(customer, ShoppingCartType.ShoppingCart, store.Id);
    }

    /// <summary>
    /// Get a value indicating whether checkout offers the payment option for a cart, asked the way nopCommerce asks
    /// </summary>
    protected async Task<bool> IsOfferedAsync(IList<ShoppingCartItem> cart)
    {
        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();
        var plugin = (await GetService<IPaymentPluginManager>().LoadActivePluginsAsync(customer, store.Id))
            .FirstOrDefault(method => method.PluginDescriptor.SystemName == GoPayDefaults.SystemName);

        return plugin is not null && !await plugin.HidePaymentMethodAsync(cart);
    }

    /// <summary>
    /// Place an order for a cart with one product through nopCommerce, with the plugin as the payment method
    /// </summary>
    protected async Task<Order> PlaceOrderAsync(decimal price = 123.45M)
    {
        var cart = await CreateCartAsync(price);
        (await IsOfferedAsync(cart)).Should().BeTrue("the payment option is offered in checkout");

        var customer = await GetCustomerAsync();
        var store = await GetService<IStoreContext>().GetCurrentStoreAsync();
        var result = await GetService<IOrderProcessingService>().PlaceOrderAsync(new ProcessPaymentRequest
        {
            StoreId = store.Id,
            CustomerId = customer.Id,
            PaymentMethodSystemName = GoPayDefaults.SystemName,
            OrderGuid = Guid.NewGuid(),
            OrderGuidGeneratedOnUtc = DateTime.UtcNow
        });
        result.Errors.Should().BeEmpty();
        result.PlacedOrder.PaymentStatus.Should().Be(PaymentStatus.Pending, "the order is placed unpaid");
        result.PlacedOrder.PaymentMethodSystemName.Should().Be(GoPayDefaults.SystemName);

        return result.PlacedOrder;
    }

    /// <summary>
    /// What nopCommerce does right after the order is placed, and again for "retry payment" on the order page:
    /// it loads the payment method and lets it send the customer on
    /// </summary>
    /// <returns>The address the customer's browser is sent to</returns>
    protected async Task<string> PostProcessPaymentAsync(Order order)
    {
        await GetService<IPaymentService>().PostProcessPaymentAsync(new PostProcessPaymentRequest { Order = order });

        var response = Context.Get<IHttpContextAccessor>().HttpContext.Response;
        response.StatusCode.Should().Be(StatusCodes.Status302Found);

        return response.Headers.Location.ToString();
    }

    /// <summary>
    /// The customer's browser comes back from the gateway
    /// </summary>
    protected async Task<IActionResult> ReturnAsync(string goPayPaymentId)
    {
        return await NewRequest().Create<GoPayPublicController>().Return(goPayPaymentId);
    }

    /// <summary>
    /// The customer presses the button that starts paying an order again
    /// </summary>
    protected async Task<IActionResult> PayAgainAsync(int orderId)
    {
        return await NewRequest().Create<GoPayPublicController>().PayAgain(orderId);
    }

    /// <summary>
    /// The customer opens the "payment failed" page of an order
    /// </summary>
    protected async Task<IActionResult> OpenPaymentFailedAsync(int orderId)
    {
        return await NewRequest().Create<GoPayPublicController>().PaymentFailed(orderId);
    }

    #endregion

    #region GoPay's server and the schedule task

    /// <summary>
    /// GoPay's server calls the notification address of a payment
    /// </summary>
    /// <returns>HTTP status GoPay is answered with</returns>
    protected async Task<int> NotifyAsync(string goPayPaymentId)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Get;
        httpContext.Request.Path = $"/{GoPayDefaults.NotificationPath}";
        httpContext.Request.QueryString = QueryString.Create("id", goPayPaymentId);

        var controller = NewServerRequest(httpContext).Create<GoPayNotificationController>();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        return (await controller.Notification(goPayPaymentId)).Should().BeAssignableTo<StatusCodeResult>().Which.StatusCode;
    }

    /// <summary>
    /// The schedule task that reads the event log runs
    /// </summary>
    protected async Task RunEventLogTaskAsync()
    {
        await NewServerRequest().Create<EventLogTask>().ExecuteAsync();
    }

    #endregion

    #region What happened

    protected static async Task<IList<GoPayPayment>> GetPaymentsAsync(int orderId)
    {
        return await GetService<IRepository<GoPayPayment>>().Table.Where(payment => payment.OrderId == orderId).OrderBy(payment => payment.Id).ToListAsync();
    }

    protected static async Task<IList<GoPayEvent>> GetEventsAsync()
    {
        return await GetService<IRepository<GoPayEvent>>().Table.OrderBy(goPayEvent => goPayEvent.Id).ToListAsync();
    }

    /// <summary>
    /// Get the entries of the system log, oldest first
    /// </summary>
    protected static async Task<IList<Log>> GetLogAsync()
    {
        return (await GetService<ILogger>().GetAllLogsAsync()).OrderBy(log => log.Id).ToList();
    }

    /// <summary>
    /// Get the alerts in the system log, oldest first
    /// </summary>
    protected static async Task<IList<Log>> GetAlertsAsync()
    {
        return (await GetLogAsync()).Where(log => log.ShortMessage.StartsWith($"{GoPayDefaults.AlertPrefix} [", StringComparison.Ordinal)).ToList();
    }

    /// <summary>
    /// Check that the result is a result page of the plugin and get its model
    /// </summary>
    protected static PaymentResultModel ShouldBePage(IActionResult result, PaymentResultPage page)
    {
        var view = result.Should().BeOfType<ViewResult>().Subject;
        view.ViewName.Should().Be(RESULT_VIEW);
        var model = view.Model.Should().BeOfType<PaymentResultModel>().Subject;
        model.Page.Should().Be(page);

        return model;
    }

    /// <summary>
    /// Check that the result sends the customer to nopCommerce's "order completed" page of an order
    /// </summary>
    protected static void ShouldBeOrderCompletedPage(IActionResult result, Order order)
    {
        var redirect = result.Should().BeOfType<RedirectToRouteResult>().Subject;
        redirect.RouteName.Should().Be(NopRouteNames.Standard.CHECKOUT_COMPLETED);
        redirect.RouteValues["orderId"].Should().Be(order.Id);
    }

    /// <summary>
    /// The order is paid by the payment exactly once: nopCommerce's note once, the plugin's note once, one "order paid" event,
    /// the payment in the transaction field
    /// </summary>
    protected static async Task ShouldBePaidOnceAsync(Order order, string goPayPaymentId)
    {
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Paid);
        stored.PaidDateUtc.Should().NotBeNull();
        stored.CaptureTransactionId.Should().Be(goPayPaymentId);

        var notes = await GetOrderNotesAsync(order.Id);
        notes.Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1, "nopCommerce marked the order as paid once");
        var paidSentence = GoPayLocaleService.LoadResources("en")["Plugins.Payments.GoPay.Sync.State.Paid"];
        notes.Count(note => note.Contains(paidSentence)).Should().Be(1, "the plugin wrote its note about the paid payment once");
        notes.Should().Contain(note => note.StartsWith($"GoPay payment {goPayPaymentId}: {paidSentence}"));

        EventRecorder.PaidOrderIds.Count(orderId => orderId == order.Id).Should().Be(1, "one OrderPaidEvent");
    }

    #endregion
}

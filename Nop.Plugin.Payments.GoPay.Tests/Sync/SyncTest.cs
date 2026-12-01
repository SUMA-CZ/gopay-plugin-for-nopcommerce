using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// Base class of the tests of the status check. nopCommerce's order services and the storage of the plugin are real;
/// GoPay (the client), the alerts and the system log of the status check are replaced and remembered.
/// Both environments are configured and accepted, the test environment is the active one.
/// The texts of the plugin are installed, so that the notes can be read
/// </summary>
public abstract class SyncTest : GoPayTest
{
    protected const string GO_ID = "8123456789";
    protected const string CLIENT_ID = "1234567890";
    protected const string CLIENT_SECRET = "cs_a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6";
    protected const string PRODUCTION_GO_ID = "8987654321";
    protected const string PRODUCTION_CLIENT_ID = "1987654321";
    protected const string PRODUCTION_CLIENT_SECRET = "cs_z9Y8x7W6v5U4t3S2r1Q0p9O8n7M6l5K4";
    protected const string PAYMENT_ID = "300000001";
    protected const string SECOND_PAYMENT_ID = "300000002";
    protected const string MARKED_AS_PAID_NOTE = "Order has been marked as paid";

    private readonly Dictionary<string, Func<Task<PaymentDetails>>> _answers = new();
    private ILanguageService _languageService;
    private ILocalizationService _localizationService;
    private IOrderService _orderService;
    private ISettingService _settingService;
    private IStoreService _storeService;
    private GoPaySynchronizer _synchronizer;

    /// <summary>
    /// Gets the client that stands in for GoPay
    /// </summary>
    protected Mock<GoPayHttpClient> Client { get; private set; }

    /// <summary>
    /// Gets the alert service of the test
    /// </summary>
    protected Mock<GoPayAlertService> AlertService { get; private set; }

    /// <summary>
    /// Gets the logger the status check writes to
    /// </summary>
    protected Mock<ILogger> Logger { get; private set; }

    /// <summary>
    /// Gets the alerts raised, oldest first
    /// </summary>
    protected List<(string Code, GoPayAlertContext Context)> Alerts { get; private set; }

    /// <summary>
    /// Gets the entries the status check wrote to the system log, oldest first
    /// </summary>
    protected List<(string Level, string Message)> LogEntries { get; private set; }

    /// <summary>
    /// Gets the status requests sent to GoPay, oldest first
    /// </summary>
    protected List<(GoPayCredentials Credentials, string PaymentId, int? OrderId)> Requests { get; private set; }

    /// <summary>
    /// Gets the status check of the test: "this request". It is built on first use, so replace its services before that
    /// </summary>
    protected GoPaySynchronizer Synchronizer => _synchronizer ??= Context.Create<FastSynchronizer>();

    /// <summary>
    /// Gets the English texts of the plugin
    /// </summary>
    protected static IDictionary<string, string> Texts => GoPayLocaleService.LoadResources("en");

    protected static IRepository<GoPayClaim> Claims => GetService<IRepository<GoPayClaim>>();

    /// <summary>
    /// Gets nopCommerce's order processing service, the same instance for every request of the fixture (see <see cref="NewContext"/>)
    /// </summary>
    protected IOrderProcessingService OrderProcessingService { get; private set; }

    [OneTimeSetUp]
    public async Task InstallTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().InstallAsync();
    }

    [OneTimeTearDown]
    public async Task UninstallTextsAsync()
    {
        await new GoPayTestContext(ServiceProvider).Get<GoPayLocaleService>().UninstallAsync();
        await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_CUSTOMER_NOTIFICATION, false);
        await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_STORE_OWNER_NOTIFICATION, false);
    }

    [SetUp]
    public async Task SetUpSyncAsync()
    {
        _synchronizer = null;
        _answers.Clear();
        FastSynchronizer.WaitTime = FastSynchronizer.DefaultWaitTime;
        Alerts = new List<(string Code, GoPayAlertContext Context)>();
        LogEntries = new List<(string Level, string Message)>();
        Requests = new List<(GoPayCredentials Credentials, string PaymentId, int? OrderId)>();

        await SaveSettingsAsync(new GoPaySettings
        {
            UseProduction = false,
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET,
            AcceptedCurrencyCodes = ["USD"]
        });
        var accountStateService = Get<GoPayAccountStateService>();
        await accountStateService.SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await accountStateService.SetCredentialsAcceptedAsync(true, PRODUCTION_GO_ID, GoPayDefaults.Scopes);

        //the test container builds every service of nopCommerce anew each time it is asked (with all the services and
        //settings below it), which takes about half a second for the order services. They keep nothing between calls,
        //so one instance per fixture serves every "request" of the tests. They are built here, not earlier:
        //the plugin has to be registered with nopCommerce by then (the plugin service keeps what it found when it was built)
        OrderProcessingService ??= GetService<IOrderProcessingService>();
        _languageService ??= GetService<ILanguageService>();
        _localizationService ??= GetService<ILocalizationService>();
        _orderService ??= GetService<IOrderService>();
        _settingService ??= GetService<ISettingService>();
        _storeService ??= GetService<IStoreService>();
        UseCoreServices(Context);

        Client = Context.Mock<GoPayHttpClient>();
        Client.Setup(client => client.GetPaymentAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<int?>()))
            .Returns(async (GoPayCredentials credentials, string paymentId, int? orderId) =>
            {
                Requests.Add((credentials, paymentId, orderId));
                if (!_answers.TryGetValue(paymentId, out var answer))
                    throw new GoPayApiException("GoPay answered with an error", 404, "NOT_FOUND", "Payment not found", $"No payment {paymentId}");

                return await answer();
            });

        AlertService = Context.Mock<GoPayAlertService>();
        AlertService.Setup(alertService => alertService.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>()))
            .Callback((string alertCode, GoPayAlertContext context) => Alerts.Add((alertCode, context)))
            .Returns(Task.CompletedTask);

        Logger = new Mock<ILogger>();
        Logger.Setup(logger => logger.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), null))
            .Callback((string message, Exception _, Nop.Core.Domain.Customers.Customer _) => LogEntries.Add(("Error", message)))
            .Returns(Task.CompletedTask);
        Logger.Setup(logger => logger.WarningAsync(It.IsAny<string>(), It.IsAny<Exception>(), null))
            .Callback((string message, Exception _, Nop.Core.Domain.Customers.Customer _) => LogEntries.Add(("Warning", message)))
            .Returns(Task.CompletedTask);
        Logger.Setup(logger => logger.InformationAsync(It.IsAny<string>(), It.IsAny<Exception>(), null))
            .Callback((string message, Exception _, Nop.Core.Domain.Customers.Customer _) => LogEntries.Add(("Information", message)))
            .Returns(Task.CompletedTask);
        Context.Use(Logger.Object);
    }

    #region Requests

    /// <summary>
    /// Run the status check of "this request"
    /// </summary>
    protected async Task<GoPaySyncResult> SyncAsync(string goPayPaymentId = PAYMENT_ID, string source = GoPayDefaults.SignalSource.NOTIFICATION)
    {
        return await Synchronizer.SynchronizeAsync(goPayPaymentId, source);
    }

    /// <summary>
    /// Build the status check of another request: its own services, the same database, the same GoPay
    /// </summary>
    protected GoPaySynchronizer NewRequest()
    {
        return NewContext().Create<FastSynchronizer>();
    }

    /// <summary>
    /// Build the services of another request: its own plugin services, the same database, the same GoPay, alerts and log
    /// </summary>
    protected GoPayTestContext NewContext()
    {
        return UseCoreServices(new GoPayTestContext(ServiceProvider))
            .Use(Client.Object)
            .Use(AlertService.Object)
            .Use(Logger.Object);
    }

    private GoPayTestContext UseCoreServices(GoPayTestContext context)
    {
        return context
            .Use(OrderProcessingService)
            .Use(_languageService)
            .Use(_localizationService)
            .Use(_orderService)
            .Use(_settingService)
            .Use(_storeService);
    }

    #endregion

    #region GoPay

    /// <summary>
    /// Create the record of a payment of an order, as the creation of the payment leaves it
    /// </summary>
    protected async Task<GoPayPayment> CreatePaymentAsync(Order order, string goPayPaymentId = PAYMENT_ID, bool isProduction = false,
        string goId = null, string state = GoPayDefaults.PaymentState.CREATED)
    {
        var payment = new GoPayPayment
        {
            OrderId = order.Id,
            StoreId = order.StoreId,
            GoPayPaymentId = goPayPaymentId,
            IsProduction = isProduction,
            GoId = goId ?? (isProduction ? PRODUCTION_GO_ID : GO_ID),
            AmountInMinorUnits = (long)(order.OrderTotal * 100),
            CurrencyCode = "USD",
            Rate = 1,
            OrderNumber = order.CustomOrderNumber,
            State = state,
            GatewayUrl = $"https://gw.sandbox.gopay.com/gw/{goPayPaymentId}",
            CreatedOnUtc = DateTime.UtcNow
        };
        await Get<GoPayPaymentRecordService>().InsertAsync(payment);

        return payment;
    }

    /// <summary>
    /// Create an unpaid order with one payment
    /// </summary>
    protected async Task<(Order Order, GoPayPayment Payment)> CreateOrderWithPaymentAsync(string goPayPaymentId = PAYMENT_ID)
    {
        var order = await CreateOrderAsync();

        return (order, await CreatePaymentAsync(order, goPayPaymentId));
    }

    /// <summary>
    /// Build GoPay's answer about a payment: what the shop created, in the passed state
    /// </summary>
    protected static PaymentDetails Details(GoPayPayment payment, string state, string paymentInstrument = null, string failReason = null,
        bool chargeFailed = false)
    {
        var details = new PaymentDetails
        {
            Id = payment.GoPayPaymentId,
            OrderNumber = payment.OrderNumber,
            State = state,
            Amount = payment.AmountInMinorUnits,
            Currency = payment.CurrencyCode,
            GatewayUrl = payment.GatewayUrl
        };
        if (paymentInstrument is not null || failReason is not null || chargeFailed)
        {
            details.Charge = new PaymentCharge
            {
                Id = "9123456789",
                State = chargeFailed ? "FAILED" : state == GoPayDefaults.PaymentState.PAID ? "SUCCEEDED" : "PROCESSING",
                PaymentInstrument = paymentInstrument is null ? null : new PaymentInstrumentData { PaymentInstrument = paymentInstrument },
                FailReason = failReason
            };
        }
        details.Json = Newtonsoft.Json.JsonConvert.SerializeObject(details);

        return details;
    }

    /// <summary>
    /// From now on GoPay answers the status request of a payment with the passed state
    /// </summary>
    protected PaymentDetails GoPayAnswers(GoPayPayment payment, string state, string paymentInstrument = null, string failReason = null,
        bool chargeFailed = false)
    {
        var details = Details(payment, state, paymentInstrument, failReason, chargeFailed);
        GoPayAnswers(payment.GoPayPaymentId, () => Task.FromResult(details));

        return details;
    }

    /// <summary>
    /// From now on GoPay answers the status request of a payment with what the function gives; throw from it for a failure
    /// </summary>
    protected void GoPayAnswers(string goPayPaymentId, Func<Task<PaymentDetails>> answer)
    {
        _answers[goPayPaymentId] = answer;
    }

    #endregion

    #region What happened

    /// <summary>
    /// Get the record of a payment as it is stored
    /// </summary>
    protected async Task<GoPayPayment> ReloadPaymentAsync(string goPayPaymentId = PAYMENT_ID)
    {
        return await Get<GoPayPaymentRecordService>().GetByGoPayPaymentIdAsync(goPayPaymentId);
    }

    /// <summary>
    /// Get the notes of an order that the plugin wrote about a payment, oldest first
    /// </summary>
    protected static async Task<IList<string>> GetPaymentNotesAsync(int orderId, string goPayPaymentId = PAYMENT_ID)
    {
        return (await GetOrderNotesAsync(orderId)).Where(note => note.StartsWith($"GoPay payment {goPayPaymentId}:")).ToList();
    }

    /// <summary>
    /// Build the note the plugin writes: the plain sentence of the text file followed by GoPay's own values
    /// </summary>
    protected static string Note(string goPayPaymentId, string resourceName, string goPayValues, params object[] arguments)
    {
        return $"GoPay payment {goPayPaymentId}: {string.Format(Texts[resourceName], arguments)} GoPay: {goPayValues}";
    }

    /// <summary>
    /// Switch on the "order paid" e-mails for the customer and the store owner; they are off after installation
    /// </summary>
    protected static async Task ActivateOrderPaidEmailsAsync()
    {
        await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_CUSTOMER_NOTIFICATION);
        await SetMessageTemplateActiveAsync(MessageTemplateSystemNames.ORDER_PAID_STORE_OWNER_NOTIFICATION);
    }

    /// <summary>
    /// Get the number of "order paid" e-mails queued for an order
    /// </summary>
    protected static async Task<int> CountOrderPaidEmailsAsync(Order order)
    {
        return (await GetQueuedEmailsAsync()).Count(email => email.Subject.EndsWith($"Order #{order.CustomOrderNumber} paid"));
    }

    /// <summary>
    /// The order was marked as paid by the payment exactly once: one note of nopCommerce, one note of the plugin, one event,
    /// one set of e-mails (when they are switched on), the payment in the transaction field, both claims completed, no alert
    /// </summary>
    protected async Task AssertPaidExactlyOnceAsync(Order order, string goPayPaymentId = PAYMENT_ID, int? orderPaidEmails = null)
    {
        var paidOrder = await ReloadOrderAsync(order.Id);
        paidOrder.PaymentStatus.Should().Be(PaymentStatus.Paid);
        paidOrder.PaidDateUtc.Should().NotBeNull();
        paidOrder.OrderStatus.Should().Be(OrderStatus.Complete);
        paidOrder.CaptureTransactionId.Should().Be(goPayPaymentId);

        var notes = await GetOrderNotesAsync(order.Id);
        notes.Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1, "nopCommerce marked the order as paid once");
        (await GetPaymentNotesAsync(order.Id, goPayPaymentId)).Should()
            .Equal(Note(goPayPaymentId, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"));

        EventRecorder.PaidOrderIds.Count(orderId => orderId == order.Id).Should().Be(1, "one OrderPaidEvent");
        if (orderPaidEmails.HasValue)
            (await CountOrderPaidEmailsAsync(order)).Should().Be(orderPaidEmails.Value, "one set of \"order paid\" e-mails");

        var claims = await Claims.Table.Where(claim => claim.OrderId == order.Id).ToListAsync();
        claims.Select(claim => claim.ClaimKey).Should().BeEquivalentTo(
            new[] { GoPayDefaults.GetPaidClaimKey(order.Id), GoPayDefaults.GetNoteClaimKey(goPayPaymentId, GoPayDefaults.PaymentState.PAID) });
        claims.Should().OnlyContain(claim => claim.CompletedOnUtc != null);

        Alerts.Should().BeEmpty();
    }

    /// <summary>
    /// Nothing happened to the order: unpaid, not cancelled, still payable, no transaction
    /// </summary>
    protected async Task<Order> AssertUnpaidAndPayableAsync(Order order)
    {
        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.OrderStatus.Should().Be(OrderStatus.Pending);
        stored.PaidDateUtc.Should().BeNull();
        stored.CaptureTransactionId.Should().BeNullOrEmpty();
        stored.Deleted.Should().BeFalse();
        OrderProcessingService.CanMarkOrderAsPaid(stored).Should().BeTrue();
        EventRecorder.PaidOrderIds.Should().NotContain(order.Id);
        EventRecorder.StatusChanges.Should().NotContain(change => change.OrderId == order.Id);

        return stored;
    }

    #endregion
}

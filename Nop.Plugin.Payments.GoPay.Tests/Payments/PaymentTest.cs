using System.Net;
using AwesomeAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Common;
using Nop.Core.Domain.Localization;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.Stores;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Common;
using Nop.Services.Directory;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Stores;
using Nop.Web.Framework.Mvc.Routing;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// Base class of the tests of creating a payment: the real payment service and the real GoPay client on a stub of GoPay
/// (<see cref="GoPayTestContext.Http"/>), orders with their own billing address, the system log emptied before each test.
/// After each test nothing written to an order note, to the system log or to a payment record may hold a secret
/// </summary>
public abstract class PaymentTest : GoPayTest
{
    protected const string GO_ID = ApiFixtures.GO_ID;
    protected const string EMAIL = "jana.novakova@example.com";
    protected const string LAST_NAME = "Nováková";
    protected const string PHONE_NUMBER = "+420 777 123 456";

    private readonly List<Language> _languages = new();
    private readonly List<int> _orderIds = new();
    private readonly List<Store> _stores = new();
    private bool _textsInstalled;

    [SetUp]
    public async Task PaymentSetUpAsync()
    {
        await GetService<ILogger>().ClearLogAsync();

        //the address of the "payment failed" page; the test container has no routes
        var urlHelper = new Mock<INopUrlHelper>();
        urlHelper.Setup(helper => helper.RouteUrl(GoPayDefaults.Route.PaymentFailed, It.IsAny<object>(), null, null, null))
            .Returns((string _, object values, string _, string _, string _) => GetFailedPageUrl((int)values.GetType().GetProperty("orderId").GetValue(values)));
        Context.Use(urlHelper.Object);

        //the merchant is alerted about the first occurrence; the thresholds have tests of their own (AlertThresholdTests)
        Context.Substitute<GoPayAlertService, ImmediateAlertService>();
    }

    [TearDown]
    public async Task PaymentTearDownAsync()
    {
        //everything the merchant can read
        var written = new List<string>();
        foreach (var orderId in _orderIds)
            written.AddRange(await GetOrderNotesAsync(orderId));
        var notesAndLog = written.Concat((await GetService<ILogger>().GetAllLogsAsync()).SelectMany(log => new[] { log.ShortMessage, log.FullMessage })).ToList();
        var records = (await GetPaymentRecordsAsync()).Select(payment => payment.LastResponse).ToList();

        if (_textsInstalled)
            await Get<GoPayLocaleService>().UninstallAsync();
        foreach (var store in _stores)
            await GetService<IStoreService>().DeleteStoreAsync(store);
        foreach (var language in _languages)
            await GetService<ILanguageService>().DeleteLanguageAsync(language);
        _textsInstalled = false;
        _stores.Clear();
        _languages.Clear();
        _orderIds.Clear();

        foreach (var text in notesAndLog.Concat(records).Where(text => !string.IsNullOrEmpty(text)))
        {
            text.Should().NotContain(ApiFixtures.CLIENT_SECRET).And.NotContain(ApiFixtures.PAYMENT_SECRET).And.NotContain(ApiFixtures.AccessToken);
        }
        foreach (var record in records)
            record.Should().NotContain("payment_secret");

        //notes and the log carry nothing about the customer: the order shows it already
        foreach (var text in notesAndLog.Where(text => !string.IsNullOrEmpty(text)))
            text.Should().NotContain(EMAIL).And.NotContain(LAST_NAME).And.NotContain("777 123 456").And.NotContain("777123456");
    }

    #region Shop

    /// <summary>
    /// Get the address of the "payment failed" page of an order, as the tests have it
    /// </summary>
    protected static string GetFailedPageUrl(int orderId)
    {
        return $"/en/gopay/payment-failed/{orderId}";
    }

    /// <summary>
    /// Save settings with the credentials of the test environment and USD accepted, changed by the test
    /// </summary>
    protected static async Task<GoPaySettings> ConfigureAsync(Action<GoPaySettings> change = null, int storeId = 0)
    {
        var settings = new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = ApiFixtures.CLIENT_ID,
            TestClientSecret = ApiFixtures.CLIENT_SECRET,
            AcceptedCurrencyCodes = ["USD"]
        };
        change?.Invoke(settings);
        await SaveSettingsAsync(settings, storeId);

        return settings;
    }

    /// <summary>
    /// Add a store; it is deleted after the test
    /// </summary>
    protected async Task<Store> AddStoreAsync(string url, int defaultLanguageId = 0)
    {
        var store = new Store
        {
            Name = "Second store",
            Url = url,
            Hosts = "second.example.com",
            DefaultLanguageId = defaultLanguageId,
            DisplayOrder = 100
        };
        await GetService<IStoreService>().InsertStoreAsync(store);
        _stores.Add(store);

        return store;
    }

    /// <summary>
    /// Add a Czech language; it is deleted after the test
    /// </summary>
    protected async Task<Language> AddCzechLanguageAsync()
    {
        var language = new Language { Name = "Čeština", LanguageCulture = "cs-CZ", UniqueSeoCode = "cs", Published = true, DisplayOrder = 100 };
        await GetService<ILanguageService>().InsertLanguageAsync(language);
        _languages.Add(language);

        //nopCommerce publishes the new language to the plugin as well; the test container has no services of the plugin and logs that
        await GetService<ILogger>().ClearLogAsync();

        return language;
    }

    /// <summary>
    /// Write the texts of the plugin to the shop, as the installation does; they are removed after the test
    /// </summary>
    protected async Task InstallTextsAsync()
    {
        await Get<GoPayLocaleService>().InstallAsync();
        _textsInstalled = true;
    }

    /// <summary>
    /// Get a text of the plugin from its text files
    /// </summary>
    protected static string GetText(string resourceName, string languageCode = "en", params object[] arguments)
    {
        return string.Format(GoPayLocaleService.LoadResources(languageCode)[resourceName], arguments);
    }

    /// <summary>
    /// Insert an unpaid order with its own billing address and the order number "N-{id}"
    /// </summary>
    protected async Task<Order> CreatePaymentOrderAsync(decimal orderTotal = 100M, string customerCurrencyCode = "USD", decimal currencyRate = 1M,
        int? storeId = null, int? languageId = null, Action<Address> changeAddress = null, Action<Order> changeOrder = null)
    {
        var address = new Address
        {
            FirstName = "Jana",
            LastName = LAST_NAME,
            Email = EMAIL,
            Company = "Firma s.r.o.",
            CountryId = (await GetService<ICountryService>().GetCountryByTwoLetterIsoCodeAsync("CZ")).Id,
            County = "Okres Praha",
            City = "Praha",
            Address1 = "Dlouhá 12",
            Address2 = "Zadní trakt",
            ZipPostalCode = "110 00",
            PhoneNumber = PHONE_NUMBER,
            FaxNumber = "+420 222 000 111",
            CreatedOnUtc = DateTime.UtcNow
        };
        changeAddress?.Invoke(address);
        await GetService<IAddressService>().InsertAddressAsync(address);

        var order = await CreateOrderAsync(orderTotal, customerCurrencyCode, currencyRate, storeId: storeId);
        order.BillingAddressId = address.Id;
        order.CustomOrderNumber = $"N-{order.Id}";
        order.CustomerLanguageId = languageId ?? order.CustomerLanguageId;
        changeOrder?.Invoke(order);
        await GetService<IOrderService>().UpdateOrderAsync(order);
        _orderIds.Add(order.Id);

        return order;
    }

    #endregion

    #region GoPay

    /// <summary>
    /// Queue a recorded answer of GoPay
    /// </summary>
    protected void Respond(HttpStatusCode statusCode, string fixture)
    {
        Context.Http.Respond(statusCode, ApiFixtures.Read(fixture));
    }

    /// <summary>
    /// Queue the access token and the answer to a created payment
    /// </summary>
    protected void RespondCreated()
    {
        Respond(HttpStatusCode.OK, "token");
        Respond(HttpStatusCode.Created, "payment-created");
    }

    /// <summary>
    /// Gets the requests that asked GoPay to create a payment
    /// </summary>
    protected IList<StubHttpMessageHandler.SentRequest> CreateRequests => Context.Http.Requests
        .Where(request => request.Uri.AbsolutePath.EndsWith("/payments", StringComparison.Ordinal))
        .ToList();

    /// <summary>
    /// Gets the content of the one request that asked GoPay to create a payment
    /// </summary>
    protected JObject SentPayment => JObject.Parse(CreateRequests.Single().Body);

    /// <summary>
    /// Gets the recorded answer to a created payment
    /// </summary>
    protected static JObject CreatedPayment => JObject.Parse(ApiFixtures.Read("payment-created"));

    #endregion

    #region What was written

    /// <summary>
    /// Start the payment of an order with the payment service of the test
    /// </summary>
    protected async Task<GoPayStartResult> StartAsync(Order order)
    {
        return await Get<GoPayPaymentService>().StartAsync(order);
    }

    /// <summary>
    /// Get the alerts in the system log, oldest first
    /// </summary>
    protected static async Task<IList<Log>> GetAlertsAsync()
    {
        return (await GetService<ILogger>().GetAllLogsAsync())
            .Where(log => log.ShortMessage.StartsWith($"{GoPayDefaults.AlertPrefix} [", StringComparison.Ordinal))
            .OrderBy(log => log.Id)
            .ToList();
    }

    /// <summary>
    /// Get the payment records, oldest first
    /// </summary>
    protected static async Task<IList<GoPayPayment>> GetPaymentRecordsAsync()
    {
        return await GetService<IRepository<GoPayPayment>>().Table.OrderBy(payment => payment.Id).ToListAsync();
    }

    /// <summary>
    /// Check that the payment of an order was not created: the order is as it was, with one note and one alert, and the customer
    /// goes to the "payment failed" page
    /// </summary>
    /// <returns>The note and the alert</returns>
    protected async Task<(string Note, Log Alert)> ShouldHaveFailedAsync(GoPayStartResult result, Order order, string alertCode)
    {
        result.Should().NotBeNull();
        result.Success.Should().BeFalse();
        result.Payment.Should().BeNull();
        result.Continued.Should().BeFalse();
        result.RedirectUrl.Should().Be(GetFailedPageUrl(order.Id));

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        stored.OrderStatus.Should().Be(OrderStatus.Pending);
        stored.CaptureTransactionId.Should().BeNullOrEmpty();
        EventRecorder.PaidOrderIds.Should().BeEmpty();

        (await GetPaymentRecordsAsync()).Should().BeEmpty();

        var notes = await GetService<IOrderService>().GetOrderNotesByOrderIdAsync(order.Id);
        notes.Should().ContainSingle();
        notes[0].DisplayToCustomer.Should().BeFalse();

        var alerts = await GetAlertsAsync();
        alerts.Should().ContainSingle();
        alerts[0].ShortMessage.Should().StartWith($"[GoPay] Alert [{alertCode}]: ");
        alerts[0].LogLevel.Should().Be(LogLevel.Error);
        alerts[0].ShortMessage.Should().Contain($" Order: {order.CustomOrderNumber} (ID {order.Id}) ");

        return (notes[0].Note, alerts[0]);
    }

    #endregion
}

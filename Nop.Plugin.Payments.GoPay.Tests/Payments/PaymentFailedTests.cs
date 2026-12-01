using System.Net;
using AwesomeAssertions;
using Moq;
using Newtonsoft.Json.Linq;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// A payment that cannot be created (PAY-5, EDG-5, CUR-5, CFG-5, ORD-5): the order stays unpaid, gets exactly one note with
/// the plain sentence followed by GoPay's own values, the merchant gets exactly one alert, the customer goes to the
/// "payment failed" page, and nothing is ever thrown
/// </summary>
[TestFixture]
public class PaymentFailedTests : PaymentTest
{
    private const string TOKEN = "token";

    /// <summary>
    /// Get the text of an alert about an order
    /// </summary>
    private static async Task<string> GetAlertTextAsync(Order order, string alertCode, string sentence, string goPayPaymentId, string goPayDetails)
    {
        var store = await GetService<IStoreService>().GetStoreByIdAsync(order.StoreId);

        return $"GoPay alert [{alertCode}]: {sentence} Store: {store.Name} (ID {store.Id}) Order: {order.CustomOrderNumber} (ID {order.Id}) " +
            $"GoPay payment: {goPayPaymentId} GoPay: {goPayDetails}";
    }

    #region GoPay answers with an error

    [TestCase(HttpStatusCode.BadRequest, "error-400")]
    [TestCase(HttpStatusCode.Forbidden, "error-403")]
    [TestCase(HttpStatusCode.Conflict, "error-409-create")]
    [TestCase(HttpStatusCode.InternalServerError, "error-500")]
    public async Task RequestRefusedByGoPay(HttpStatusCode statusCode, string fixture)
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        Respond(HttpStatusCode.OK, TOKEN);
        Respond(statusCode, fixture);
        var order = await CreatePaymentOrderAsync(orderTotal: 123.45M);

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        var error = JObject.Parse(ApiFixtures.Read(fixture));
        var goPayDetails = $"HTTP {(int)statusCode}, {error.Value<string>("error")}, {error.Value<string>("message")}, {error.Value<string>("detail")}";
        var sentence = "The payment of 123.45 USD could not be created because GoPay answered with an error. The order stays unpaid and the customer can pay it again.";

        note.Should().Be($"{sentence} GoPay: {goPayDetails}");
        alert.ShortMessage.Should().Be(await GetAlertTextAsync(order, "payment-create-failing", sentence, "-", goPayDetails));
        CreateRequests.Should().ContainSingle("a refused request is not repeated");
    }

    [Test]
    public async Task CurrencyRefusedByGoPay()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);
        Respond(HttpStatusCode.OK, TOKEN);
        Context.Http.Respond(HttpStatusCode.BadRequest,
            """{"code":400,"error":"BAD_REQUEST","message":"Invalid request parameter","detail":"currency EUR is not enabled for the eshop"}""");
        var order = await CreatePaymentOrderAsync(customerCurrencyCode: "EUR", currencyRate: 0.9M);

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.CURRENCY_REFUSED);
        var sentence = "The payment could not be created because GoPay refused the currency EUR. Ask GoPay whether your contract covers this currency, " +
            "or untick it among the accepted currencies of the plugin.";
        var goPayDetails = "HTTP 400, BAD_REQUEST, Invalid request parameter, currency EUR is not enabled for the eshop";

        note.Should().Be($"{sentence} GoPay: {goPayDetails}");
        alert.ShortMessage.Should().Be(await GetAlertTextAsync(order, "currency-refused", sentence, "-", goPayDetails));
    }

    [Test]
    public async Task CredentialsRejectedWhenTheAccessTokenIsAskedFor()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        var sentence = "The payment could not be created because GoPay rejected the credentials. The payment option is not offered in checkout until GoPay accepts them. " +
            "Check the GoID, the Client ID and the Client Secret on the configuration page of the plugin.";
        //the words of the recorded answer "error-401"
        var goPayDetails = "HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret";

        note.Should().Be($"{sentence} GoPay: {goPayDetails}");
        alert.ShortMessage.Should().Be(await GetAlertTextAsync(order, "credentials-rejected", sentence, "-", goPayDetails));
        CreateRequests.Should().BeEmpty();

        //the payment option leaves the checkout: the credentials are no longer accepted
        var accountState = await new GoPayTestContext(ServiceProvider).Get<GoPayAccountStateService>().GetAsync(false, GO_ID);
        accountState.CredentialsAccepted.Should().BeFalse();
        accountState.CredentialsError.Should().Be(goPayDetails);
        accountState.GrantedScopes.Should().Be(GoPayDefaults.Scopes, "what was granted earlier is left as it is");
        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();
    }

    [Test]
    public async Task CredentialsRejectedWhenThePaymentIsAskedFor()
    {
        await ConfigureAsync();
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);

        //GoPay no longer takes the token, and not the renewed one either
        Respond(HttpStatusCode.OK, TOKEN);
        Respond(HttpStatusCode.Unauthorized, "error-401");
        Respond(HttpStatusCode.OK, TOKEN);
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeFalse();
    }

    [Test]
    public async Task CredentialsKnownToBeRejectedAreNotAlertedAgain()
    {
        //the merchant was alerted when GoPay rejected the credentials first; a customer who pays an order again
        //meets the same rejection: the order gets its note, the system log an ordinary entry
        await InstallTextsAsync();
        await ConfigureAsync();
        (await Get<GoPayAccountStateService>().SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, UNAUTHORIZED")).Should().BeTrue();
        Respond(HttpStatusCode.Unauthorized, "error-401");
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        result.Success.Should().BeFalse();
        result.RedirectUrl.Should().Be(GetFailedPageUrl(order.Id));
        (await GetPaymentRecordsAsync()).Should().BeEmpty();
        var sentence = GetText("Plugins.Payments.GoPay.Payment.Failed.CredentialsRejected");
        const string goPayDetails = "HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret";
        (await GetOrderNotesAsync(order.Id)).Should().Equal($"{sentence} GoPay: {goPayDetails}");

        (await GetAlertsAsync()).Should().BeEmpty("the rejection is known already");
        var log = (await GetService<ILogger>().GetAllLogsAsync()).Should().ContainSingle().Subject;
        log.LogLevel.Should().Be(LogLevel.Error);
        log.ShortMessage.Should().Be($"Payments.GoPay: {sentence} Order: {order.CustomOrderNumber} (ID {order.Id}). GoPay: {goPayDetails}");
        (await Get<GoPayAccountStateService>().GetAsync(false, GO_ID)).CredentialsError.Should().Be(goPayDetails);
    }

    [Test]
    public async Task OtherFailuresLeaveTheCredentialsAccepted()
    {
        await ConfigureAsync();
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        Respond(HttpStatusCode.OK, TOKEN);
        Respond(HttpStatusCode.Forbidden, "error-403");
        var order = await CreatePaymentOrderAsync();

        await ShouldHaveFailedAsync(await StartAsync(order), order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();
    }

    #endregion

    #region GoPay does not answer, or its answer cannot be used

    [Test]
    public async Task GoPayCannotBeReached()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        Context.Http.Respond(_ => throw new HttpRequestException("Connection refused (gw.sandbox.gopay.com:443)"));
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        var sentence = "The payment could not be created because GoPay did not answer. The order stays unpaid and the customer can pay it again.";
        note.Should().StartWith($"{sentence} GoPay: ").And.Contain("Connection refused");
        alert.ShortMessage.Should().StartWith($"GoPay alert [payment-create-failing]: {sentence} Store: ").And.Contain(" GoPay payment: - GoPay: ").And.Contain("Connection refused");
    }

    [Test]
    public async Task GoPayDoesNotAnswerInTime()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        Respond(HttpStatusCode.OK, TOKEN);
        Context.Http.Respond(_ => throw new TaskCanceledException("The request was canceled due to the configured timeout"));
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, _) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        note.Should().StartWith("The payment could not be created because GoPay did not answer. ").And.Contain(" GoPay: GoPay did not answer POST ");
    }

    [Test]
    public async Task AnswerOfGoPayCannotBeRead()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        Respond(HttpStatusCode.OK, TOKEN);
        Context.Http.Respond(HttpStatusCode.Created, """{"state":"CREATED"}""");
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        note.Should().StartWith("The payment of 100.00 USD could not be created because GoPay answered with an error. ").And.Contain("HTTP 201").And.Contain("could not be read");
        alert.ShortMessage.Should().Contain("could not be read");
    }

    [Test]
    public async Task AnswerOfGoPayHasNoGatewayAddress()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        Respond(HttpStatusCode.OK, TOKEN);
        Context.Http.Respond(HttpStatusCode.Created, """{"id":"300000009","state":"CREATED"}""");
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        var sentence = "GoPay created the payment 300000009, but the shop could not store it, so the customer was not sent to the gateway. " +
            "See the system log. The order stays unpaid and the customer can pay it again.";
        note.Should().Be(sentence);
        alert.ShortMessage.Should().Be(await GetAlertTextAsync(order, "payment-create-failing", sentence, "300000009", "-"));
    }

    #endregion

    #region The shop cannot go on

    [Test]
    public async Task RecordOfThePaymentCannotBeStored()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        RespondCreated();
        Context.Mock<GoPayPaymentRecordService>().Setup(service => service.InsertAsync(It.IsAny<GoPayPayment>())).ThrowsAsync(new InvalidOperationException("the database is busy"));
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        //the customer is not sent to a payment nothing in the shop would ever mark as paid
        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        note.Should().StartWith($"GoPay created the payment {ApiFixtures.PAYMENT_ID}, but the shop could not store it");
        alert.ShortMessage.Should().Contain($" GoPay payment: {ApiFixtures.PAYMENT_ID} GoPay: -");

        //what went wrong is in the system log, next to the alert
        (await GetService<ILogger>().GetAllLogsAsync()).Should().Contain(log =>
            log.ShortMessage.StartsWith("Payments.GoPay: ") && log.ShortMessage.Contains(ApiFixtures.PAYMENT_ID) && log.FullMessage.Contains("the database is busy"));
    }

    [Test]
    public async Task NoCurrencyToCharge()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings => settings.AcceptedCurrencyCodes = ["EUR"]);
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, alert) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        var sentence = "The payment could not be created because there is no currency to charge: the customer's currency USD is not accepted and no fallback currency can be used. " +
            "Check the accepted currencies and the fallback currency on the configuration page of the plugin.";
        note.Should().Be(sentence);
        alert.ShortMessage.Should().Be(await GetAlertTextAsync(order, "payment-create-failing", sentence, "-", "-"));
        Context.Http.Requests.Should().BeEmpty("GoPay is not asked");
    }

    [Test]
    public async Task PluginIsNotConfiguredForTheEnvironmentInUse()
    {
        await InstallTextsAsync();
        await ConfigureAsync(settings => settings.UseProduction = true);
        var order = await CreatePaymentOrderAsync();

        var result = await StartAsync(order);

        var (note, _) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        note.Should().Be("The payment could not be created because the GoID, the Client ID or the Client Secret of the environment in use is not filled in for this store.");
        Context.Http.Requests.Should().BeEmpty("the test credentials are not used for a store that is set to production");
    }

    [Test]
    public async Task StoreOfTheOrderHasNoAddress()
    {
        await InstallTextsAsync();
        await ConfigureAsync();
        var store = await AddStoreAsync(" ");
        var order = await CreatePaymentOrderAsync(storeId: store.Id);

        var result = await StartAsync(order);

        var (note, _) = await ShouldHaveFailedAsync(result, order, GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        note.Should().Be("The payment could not be created because of an error in the shop. See the system log. The order stays unpaid and the customer can pay it again.");
        Context.Http.Requests.Should().BeEmpty("GoPay is not given the address of another store or of the current request");
    }

    #endregion

    #region Never throws

    [Test]
    public async Task NothingIsThrownWhenNotesAlertsAndTheLogFailToo()
    {
        await ConfigureAsync();
        Respond(HttpStatusCode.OK, TOKEN);
        Respond(HttpStatusCode.InternalServerError, "error-500");
        var order = await CreatePaymentOrderAsync();

        var orderService = new Mock<IOrderService>();
        orderService.Setup(service => service.InsertOrderNoteAsync(It.IsAny<OrderNote>())).ThrowsAsync(new InvalidOperationException("no notes"));
        Context.Use(orderService.Object);
        var logger = new Mock<ILogger>();
        logger.Setup(service => service.InsertLogAsync(It.IsAny<LogLevel>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Customer>())).ThrowsAsync(new InvalidOperationException("no log"));
        logger.Setup(service => service.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>())).ThrowsAsync(new InvalidOperationException("no log"));
        logger.Setup(service => service.WarningAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>())).ThrowsAsync(new InvalidOperationException("no log"));
        Context.Use(logger.Object);
        Context.Mock<GoPayAlertService>().Setup(service => service.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>())).ThrowsAsync(new InvalidOperationException("no alerts"));

        GoPayStartResult result = null;
        await FluentActions.Awaiting(async () => result = await StartAsync(order)).Should().NotThrowAsync();

        result.Success.Should().BeFalse();
        result.RedirectUrl.Should().Be(GetFailedPageUrl(order.Id));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await GetPaymentRecordsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task NothingIsThrownForAnOrderThatDoesNotExist()
    {
        await ConfigureAsync();

        GoPayStartResult missing = null;
        GoPayStartResult none = null;
        await FluentActions.Awaiting(async () => missing = await StartAsync(new Order { Id = int.MaxValue, CustomOrderNumber = "gone" })).Should().NotThrowAsync();
        await FluentActions.Awaiting(async () => none = await StartAsync(null)).Should().NotThrowAsync();

        missing.Success.Should().BeFalse();
        missing.RedirectUrl.Should().Be(GetFailedPageUrl(int.MaxValue));
        none.Success.Should().BeFalse();
        none.RedirectUrl.Should().BeNull("the payment method then builds the address itself");
        Context.Http.Requests.Should().BeEmpty();
        (await GetPaymentRecordsAsync()).Should().BeEmpty();
    }

    #endregion

    #region Orders that get no payment

    private static IEnumerable<TestCaseData> OrdersThatAreNotWaitingForAPayment()
    {
        yield return new TestCaseData((Action<Order>)(order => order.PaymentStatus = PaymentStatus.Paid)).SetName("{m}(paid)");
        yield return new TestCaseData((Action<Order>)(order => order.PaymentStatus = PaymentStatus.Refunded)).SetName("{m}(refunded)");
        yield return new TestCaseData((Action<Order>)(order => order.OrderStatus = OrderStatus.Cancelled)).SetName("{m}(cancelled)");
        yield return new TestCaseData((Action<Order>)(order => order.Deleted = true)).SetName("{m}(deleted)");
        yield return new TestCaseData((Action<Order>)(order => order.PaymentMethodSystemName = "Payments.CheckMoneyOrder")).SetName("{m}(another payment method)");
    }

    [TestCaseSource(nameof(OrdersThatAreNotWaitingForAPayment))]
    public async Task NoPaymentIsCreatedForAnOrderThatIsNotWaitingForOne(Action<Order> change)
    {
        await ConfigureAsync();
        var order = await CreatePaymentOrderAsync(changeOrder: change);

        var result = await StartAsync(order);

        result.Success.Should().BeFalse();
        result.RedirectUrl.Should().Be(GetFailedPageUrl(order.Id));
        Context.Http.Requests.Should().BeEmpty("GoPay is not asked");
        (await GetPaymentRecordsAsync()).Should().BeEmpty();
        (await GetOrderNotesAsync(order.Id)).Should().BeEmpty();
        (await GetAlertsAsync()).Should().BeEmpty("nothing is wrong with GoPay");
    }

    #endregion
}

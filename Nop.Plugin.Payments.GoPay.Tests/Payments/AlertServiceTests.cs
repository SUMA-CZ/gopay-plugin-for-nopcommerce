using System.Reflection;
using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Services.Logging;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Payments;

/// <summary>
/// The alert in the system log (ALR-1, ALR-4, ALR-6): one entry per alert,
/// "[GoPay] Alert [code]: sentence Store: ... Order: ... GoPay payment: ... GoPay: ...", at the level of the code.
/// The prefix, the codes and the levels are documented behaviour
/// </summary>
[TestFixture]
public class AlertServiceTests : PaymentTest
{
    private const string SENTENCE = "Something happened. Do this about it.";
    private const string GOPAY_DETAILS = "HTTP 409, CONFLICT, Operation not allowed in the current state";

    /// <summary>
    /// The codes and the levels as the plan documents them (D10)
    /// </summary>
    private static readonly Dictionary<string, LogLevel> _documented = new()
    {
        ["credentials-rejected"] = LogLevel.Error,
        ["payment-create-failing"] = LogLevel.Error,
        ["currency-refused"] = LogLevel.Error,
        ["payment-mismatch"] = LogLevel.Error,
        ["paid-order-cancelled"] = LogLevel.Error,
        ["second-payment"] = LogLevel.Error,
        ["refund-failed"] = LogLevel.Error,
        ["event-log-unreadable"] = LogLevel.Warning
    };

    private static IEnumerable<TestCaseData> DocumentedCodes => _documented.Select(code => new TestCaseData(code.Key, code.Value));

    private static async Task<IList<Log>> GetLogAsync()
    {
        return (await GetService<ILogger>().GetAllLogsAsync()).OrderBy(log => log.Id).ToList();
    }

    private static async Task<Store> GetFirstStoreAsync()
    {
        return (await GetService<IStoreService>().GetAllStoresAsync()).First();
    }

    [Test]
    public void CodesOfThePluginAreTheDocumentedOnes()
    {
        var codes = typeof(GoPayDefaults.AlertCode).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue())
            .ToList();

        codes.Should().BeEquivalentTo(_documented.Keys);
        GoPayDefaults.AlertCode.WarningCodes.Should().BeEquivalentTo(_documented.Where(code => code.Value == LogLevel.Warning).Select(code => code.Key));
        GoPayDefaults.AlertPrefix.Should().Be("[GoPay] Alert");
    }

    [TestCaseSource(nameof(DocumentedCodes))]
    public async Task WritesOneLogEntryInTheDocumentedFormAtTheLevelOfTheCode(string alertCode, LogLevel logLevel)
    {
        var order = await CreatePaymentOrderAsync();
        var store = await GetFirstStoreAsync();

        await Get<GoPayAlertService>().RaiseAsync(alertCode, new GoPayAlertContext
        {
            Message = SENTENCE,
            Order = order,
            GoPayPaymentId = ApiFixtures.PAYMENT_ID,
            GoPayDetails = GOPAY_DETAILS
        });

        var log = (await GetLogAsync()).Should().ContainSingle().Subject;
        log.ShortMessage.Should().Be($"[GoPay] Alert [{alertCode}]: {SENTENCE} Store: {store.Name} (ID {store.Id}) Order: N-{order.Id} (ID {order.Id}) " +
            $"GoPay payment: {ApiFixtures.PAYMENT_ID} GoPay: {GOPAY_DETAILS}");
        log.LogLevel.Should().Be(logLevel);
        log.FullMessage.Should().BeNullOrEmpty();
        log.CustomerId.Should().BeNull("an entry bound to a guest would be deleted together with the guest");
    }

    [Test]
    public async Task WritesADashForWhatTheAlertIsNotAbout()
    {
        var store = await GetFirstStoreAsync();
        var alertService = Get<GoPayAlertService>();

        await alertService.RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, new GoPayAlertContext { Message = $"  {SENTENCE} ", StoreId = store.Id });
        await alertService.RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, new GoPayAlertContext { Message = SENTENCE, GoPayPaymentId = " ", GoPayDetails = string.Empty });

        (await GetLogAsync()).Select(log => log.ShortMessage).Should().Equal(
            $"[GoPay] Alert [event-log-unreadable]: {SENTENCE} Store: {store.Name} (ID {store.Id}) Order: - GoPay payment: - GoPay: -",
            $"[GoPay] Alert [event-log-unreadable]: {SENTENCE} Store: - Order: - GoPay payment: - GoPay: -");
    }

    [Test]
    public async Task NamesTheStoreTheCallerGivesBeforeTheStoreOfTheOrder()
    {
        var second = await AddStoreAsync("https://second.example.com/");
        var order = await CreatePaymentOrderAsync();

        await Get<GoPayAlertService>().RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_MISMATCH, new GoPayAlertContext { Message = SENTENCE, Order = order, StoreId = second.Id });

        (await GetLogAsync()).Should().ContainSingle().Which.ShortMessage.Should().Contain($" Store: Second store (ID {second.Id}) Order: N-{order.Id} (ID {order.Id}) ");
    }

    [Test]
    public async Task WithoutASentenceOfTheCallerTheGeneralOneOfTheCodeIsWrittenInTheDefaultLanguageOfTheStore()
    {
        var czech = await AddCzechLanguageAsync();
        await InstallTextsAsync();
        var first = await GetFirstStoreAsync();
        var second = await AddStoreAsync("https://second.example.com/", czech.Id);
        var alertService = Get<GoPayAlertService>();

        await alertService.RaiseAsync(GoPayDefaults.AlertCode.SECOND_PAYMENT, new GoPayAlertContext { StoreId = first.Id });
        await alertService.RaiseAsync(GoPayDefaults.AlertCode.SECOND_PAYMENT, new GoPayAlertContext { StoreId = second.Id, Message = " " });
        await alertService.RaiseAsync("not-a-code", new GoPayAlertContext { StoreId = first.Id });

        var log = await GetLogAsync();
        log.Select(entry => entry.ShortMessage).Should().Equal(
            $"[GoPay] Alert [second-payment]: {GetText("Plugins.Payments.GoPay.Alerts.second-payment")} Store: {first.Name} (ID {first.Id}) Order: - GoPay payment: - GoPay: -",
            $"[GoPay] Alert [second-payment]: {GetText("Plugins.Payments.GoPay.Alerts.second-payment", "cs")} Store: Second store (ID {second.Id}) Order: - GoPay payment: - GoPay: -",
            $"[GoPay] Alert [not-a-code]: Store: {first.Name} (ID {first.Id}) Order: - GoPay payment: - GoPay: -");
        log[2].LogLevel.Should().Be(LogLevel.Error, "only the documented warning codes are warnings");
    }

    [Test]
    public void EveryCodeHasAGeneralSentenceInBothLanguages()
    {
        foreach (var languageCode in new[] { "en", "cs" })
        {
            var resources = GoPayLocaleService.LoadResources(languageCode);
            resources.Keys.Where(name => name.StartsWith("Plugins.Payments.GoPay.Alerts.", StringComparison.Ordinal))
                .Should().BeEquivalentTo(_documented.Keys.Select(code => $"Plugins.Payments.GoPay.Alerts.{code}"));
        }
    }

    [Test]
    public async Task SecretsGivenByTheCallerAreNotWritten()
    {
        await Get<GoPayAlertService>().RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
        {
            Message = $"The secret {ApiFixtures.CLIENT_SECRET} was rejected.",
            GoPayDetails = $"HTTP 401, Authorization: Bearer {ApiFixtures.AccessToken}, payment_secret={ApiFixtures.PAYMENT_SECRET}"
        });

        var log = (await GetLogAsync()).Should().ContainSingle().Subject;
        log.ShortMessage.Should().StartWith("[GoPay] Alert [credentials-rejected]: The secret ").And.Contain("HTTP 401")
            .And.NotContain(ApiFixtures.CLIENT_SECRET).And.NotContain(ApiFixtures.AccessToken).And.NotContain(ApiFixtures.PAYMENT_SECRET);
    }

    [Test]
    public async Task StoreThatCannotBeReadIsNamedByItsIdentifier()
    {
        var storeService = new Mock<IStoreService>();
        storeService.Setup(service => service.GetStoreByIdAsync(It.IsAny<int>())).ThrowsAsync(new InvalidOperationException("the database is busy"));
        Context.Use(storeService.Object);

        await Get<GoPayAlertService>().RaiseAsync(GoPayDefaults.AlertCode.REFUND_FAILED, new GoPayAlertContext { Message = SENTENCE, StoreId = 7 });

        (await GetAlertsAsync()).Should().ContainSingle().Which.ShortMessage.Should().Be($"[GoPay] Alert [refund-failed]: {SENTENCE} Store: ID 7 Order: - GoPay payment: - GoPay: -");
    }

    [Test]
    public async Task NeverThrowsIntoTheCaller()
    {
        var logger = new Mock<ILogger>();
        logger.Setup(service => service.InsertLogAsync(It.IsAny<LogLevel>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Customer>())).ThrowsAsync(new InvalidOperationException("no log"));
        Context.Use(logger.Object);
        var alertService = Get<GoPayAlertService>();

        await FluentActions.Awaiting(() => alertService.RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, new GoPayAlertContext { Message = SENTENCE })).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => alertService.RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, null)).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => alertService.RaiseAsync(null, new GoPayAlertContext())).Should().NotThrowAsync();

        logger.Verify(service => service.InsertLogAsync(LogLevel.Error, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<Customer>()), Times.Exactly(3));
    }
}

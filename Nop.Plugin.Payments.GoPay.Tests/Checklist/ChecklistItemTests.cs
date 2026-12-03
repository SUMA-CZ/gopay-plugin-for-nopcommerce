using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Customers;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Domain.ScheduleTasks;
using Nop.Core.Domain.Stores;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Checklist;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Customers;
using Nop.Services.Directory;
using Nop.Services.Messages;
using Nop.Services.Payments;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checklist;

/// <summary>
/// Each item of the checklist in each of its states (CHL-3): what it finds, how serious it is and where it sends the merchant
/// </summary>
[TestFixture]
public class ChecklistItemTests : GoPayTest
{
    private const string GO_ID = "8123456789";

    private GoPayChecklistContext _context;
    private Mock<ISettingService> _settingService;
    private PaymentSettings _paymentSettings;
    private CatalogSettings _catalogSettings;
    private OrderSettings _orderSettings;
    private Mock<IScheduleTaskService> _scheduleTaskService;

    private static IDictionary<string, string> Texts => GoPayLocaleService.LoadResources("en");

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
    public void SetUpChecklist()
    {
        var settings = new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = "client",
            TestClientSecret = "secret",
            AcceptedCurrencyCodes = ["USD", "EUR"]
        };
        _context = new GoPayChecklistContext
        {
            StoreScope = 0,
            Settings = settings,
            Credentials = new GoPayCredentials(false, GO_ID, "client", "secret", false),
            Stores = new List<Store> { new() { Id = 1, Name = "Main store", Url = "https://shop.example.com/" } },
            ContactGoPay = true
        };

        //the settings of nopCommerce the items read; a write would not be set up and is looked for at the end of each test
        _paymentSettings = new PaymentSettings { ActivePaymentMethodSystemNames = [GoPayDefaults.SystemName], AllowRePostingPayments = true };
        _catalogSettings = new CatalogSettings { IgnoreAcl = true };
        _orderSettings = new OrderSettings { AutoCancelEnabled = false, AutoCancelDelay = 48 * 60, AutoCancelIgnoredPaymentMethods = [] };
        _settingService = new Mock<ISettingService>();
        _settingService.Setup(service => service.LoadSettingAsync<PaymentSettings>(It.IsAny<int>())).ReturnsAsync(() => _paymentSettings);
        _settingService.Setup(service => service.LoadSettingAsync<CatalogSettings>(It.IsAny<int>())).ReturnsAsync(() => _catalogSettings);
        _settingService.Setup(service => service.LoadSettingAsync<OrderSettings>(It.IsAny<int>())).ReturnsAsync(() => _orderSettings);
        _settingService.Setup(service => service.LoadSettingAsync<EmailAccountSettings>(It.IsAny<int>())).ReturnsAsync(new EmailAccountSettings { DefaultEmailAccountId = 1 });
        Context.Use(_settingService.Object);

        _scheduleTaskService = new Mock<IScheduleTaskService>();
        Context.Use(_scheduleTaskService.Object);
    }

    [TearDown]
    public void NothingOfNopCommerceWasWritten()
    {
        _settingService.Invocations.Select(invocation => invocation.Method.Name).Distinct().Should().BeSubsetOf(
            new[] { nameof(ISettingService.LoadSettingAsync) }, "the checklist only reads the settings of nopCommerce");
        _scheduleTaskService.Invocations.Select(invocation => invocation.Method.Name).Distinct().Should().BeSubsetOf(
            new[] { nameof(IScheduleTaskService.GetTaskByTypeAsync) });
    }

    private async Task<IList<GoPayChecklistResult>> CheckAsync<TItem>() where TItem : IGoPayChecklistItem
    {
        //a new item each time: a test changes the shop between two looks
        return await Context.Create<TItem>().CheckAsync(_context);
    }

    private static string Text(string name, params object[] arguments)
    {
        return string.Format(Texts[$"Plugins.Payments.GoPay.Checklist.{name}"], arguments);
    }

    private static void ShouldBe(IList<GoPayChecklistResult> results, params (GoPayChecklistStatus Status, string Message)[] expected)
    {
        results.Select(result => (result.Status, result.Message)).Should().Equal(expected);
    }

    #region Credentials

    private Mock<GoPayHttpClient> GoPayAnswersTheCheck(GoPayCredentialsCheckResult result)
    {
        var client = Context.Mock<GoPayHttpClient>();
        client.Setup(goPay => goPay.CheckCredentialsAsync(It.IsAny<GoPayCredentials>())).ReturnsAsync(result);

        return client;
    }

    [Test]
    public async Task CredentialsThatAreNotFilledInAreAProblem()
    {
        var client = GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Accepted = true });
        _context.Credentials = null;

        var results = await CheckAsync<CredentialsChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Credentials.Missing", "Test environment")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.ConfigurationPart.Connection);
        client.Verify(goPay => goPay.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never);
    }

    [Test]
    public async Task CredentialsAcceptedByGoPayWithAllPermissionsAreOkAndTheAccountIsMarkedAccepted()
    {
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = GoPayDefaults.Scopes });

        var results = await CheckAsync<CredentialsChecklistItem>();

        ShouldBe(results,
            (GoPayChecklistStatus.Ok, Text("Credentials.Accepted", "Test environment", GO_ID)),
            (GoPayChecklistStatus.Ok, Text("Permissions.Granted")));
        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();
    }

    [Test]
    public async Task CredentialsRejectedByGoPayAreAProblemWithGoPaysOwnWordsAndTheAccountIsMarkedRejected()
    {
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await MakeTheLastCheckOldAsync();
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Invalid credentials") });

        var results = await CheckAsync<CredentialsChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Credentials.Rejected", "Test environment", "HTTP 401, UNAUTHORIZED, Invalid credentials")));
        (await Get<GoPayAccountStateService>().AreCredentialsRejectedAsync(false, GO_ID)).Should().BeTrue();
    }

    [Test]
    public async Task RejectionFoundByTheChecklistIsAlertedOnce()
    {
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await MakeTheLastCheckOldAsync();
        var alerts = new List<(string Code, GoPayAlertContext Context)>();
        Context.Mock<GoPayAlertService>().Setup(service => service.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>()))
            .Callback((string code, GoPayAlertContext context) => alerts.Add((code, context)))
            .Returns(Task.CompletedTask);
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Invalid credentials") });

        await CheckAsync<CredentialsChecklistItem>();
        await MakeTheLastCheckOldAsync();
        await CheckAsync<CredentialsChecklistItem>();

        var alert = alerts.Should().ContainSingle().Subject;
        alert.Code.Should().Be(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        alert.Context.StoreId.Should().BeNull("the checklist was evaluated for all stores");
        alert.Context.GoPayDetails.Should().Be("HTTP 401, UNAUTHORIZED, Invalid credentials");
    }

    [TestCase(200)]
    [TestCase(302)]
    [TestCase(408)]
    [TestCase(429)]
    [TestCase(503)]
    public async Task AnswerThatIsNoRefusalLeavesAcceptedCredentialsAccepted(int statusCode)
    {
        //an answer that cannot be read, a redirection, a time limit or too many requests say nothing about the credentials
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await MakeTheLastCheckOldAsync();
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay answered", statusCode) });

        (await CheckAsync<CredentialsChecklistItem>())[0].Status.Should().Be(GoPayChecklistStatus.Warning);

        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();
    }

    [Test]
    public async Task GoPayThatDoesNotAnswerLeavesAcceptedCredentialsAcceptedWithAWarning()
    {
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await MakeTheLastCheckOldAsync();
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay did not answer within 10 seconds") });

        var results = await CheckAsync<CredentialsChecklistItem>();

        results[0].Status.Should().Be(GoPayChecklistStatus.Warning);
        results[0].Message.Should().Be(Text("Credentials.NoAnswer", "Test environment", "GoPay did not answer within 10 seconds"));
        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();
    }

    [Test]
    public async Task CredentialsNobodyCouldAskGoPayAboutAreAProblemAndNotARejection()
    {
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay did not answer within 10 seconds") });

        var results = await CheckAsync<CredentialsChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Credentials.NotChecked", "Test environment", "GoPay did not answer within 10 seconds")));
        (await Get<GoPayAccountStateService>().AreCredentialsRejectedAsync(false, GO_ID)).Should().BeFalse();
    }

    [TestCase("payment:read", GoPayChecklistStatus.Problem)]
    [TestCase("payment:write", GoPayChecklistStatus.Problem)]
    [TestCase("event:read", GoPayChecklistStatus.Problem)]
    [TestCase("shared:read", GoPayChecklistStatus.Warning)]
    public async Task PermissionGoPayDidNotGrantIsNamedWithWhatDoesNotWorkWithoutIt(string scope, GoPayChecklistStatus status)
    {
        var granted = string.Join(' ', GoPayDefaults.Scopes.Split(' ').Where(item => item != scope));
        GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = granted, MissingScopes = [scope] });

        var results = await CheckAsync<CredentialsChecklistItem>();

        results.Should().HaveCount(2);
        results[1].Status.Should().Be(status);
        results[1].Message.Should().Be(Text($"Permissions.Missing.{scope}", scope));
    }

    [Test]
    public async Task GoPayIsNotContactedWhenTheCallerDoesNotAllowItOrWhenItWasAskedAMomentAgo()
    {
        var client = GoPayAnswersTheCheck(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = GoPayDefaults.Scopes });
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);

        //asked a moment ago: the page is shown right after its credentials were saved and checked
        (await CheckAsync<CredentialsChecklistItem>())[0].Status.Should().Be(GoPayChecklistStatus.Ok);
        client.Verify(goPay => goPay.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never);

        await MakeTheLastCheckOldAsync();
        _context.ContactGoPay = false;
        (await CheckAsync<CredentialsChecklistItem>())[0].Status.Should().Be(GoPayChecklistStatus.Ok);
        client.Verify(goPay => goPay.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never);

        _context.ContactGoPay = true;
        await CheckAsync<CredentialsChecklistItem>();
        client.Verify(goPay => goPay.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Once);
    }

    private async Task MakeTheLastCheckOldAsync()
    {
        await Get<GoPayAccountStateService>().UpdateAsync(false, GO_ID, state => state.CredentialsCheckedOnUtc = DateTime.UtcNow.AddMinutes(-5));
    }

    #endregion

    #region Shared account

    private void StoresUse(params (string GoId, string ClientId, string ClientSecret)[] credentials)
    {
        var storeService = new Mock<IStoreService>();
        storeService.Setup(service => service.GetAllStoresAsync())
            .ReturnsAsync(credentials.Select((_, index) => new Store { Id = index + 1, Name = $"Store {index + 1}" }).ToList());
        Context.Use(storeService.Object);
        _settingService.Setup(service => service.LoadSettingAsync<GoPaySettings>(It.IsAny<int>())).ReturnsAsync((int storeId) => new GoPaySettings
        {
            TestGoId = credentials[storeId - 1].GoId,
            TestClientId = credentials[storeId - 1].ClientId,
            TestClientSecret = credentials[storeId - 1].ClientSecret
        });
    }

    [Test]
    public async Task StoresWithTheSameCredentialsOrWithAccountsOfTheirOwnAreOk()
    {
        StoresUse((GO_ID, "client", "secret"), (GO_ID, "client", "secret"), ("8987654321", "other", "secret"), (null, null, null));

        ShouldBe(await CheckAsync<SharedAccountChecklistItem>(), (GoPayChecklistStatus.Ok, Text("SharedAccount.Ok")));
    }

    [TestCase("other", "secret")]
    [TestCase("client", "other")]
    public async Task StoresThatShareAGoIdWithDifferentCredentialsAreAWarning(string clientId, string clientSecret)
    {
        StoresUse((GO_ID, "client", "secret"), (GO_ID, clientId, clientSecret), ("8987654321", "other", "secret"));

        var results = await CheckAsync<SharedAccountChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Warning, Text("SharedAccount.Different", GO_ID, "Store 1, Store 2")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.ConfigurationPart.Connection);
    }

    #endregion

    #region Payment method

    private void PluginIs(IList<int> limitedToRoles = null, IList<int> limitedToStores = null, IList<int> restrictedCountries = null)
    {
        var paymentMethod = new Mock<IPaymentMethod>();
        paymentMethod.SetupGet(method => method.PluginDescriptor).Returns(new PluginDescriptor
        {
            SystemName = GoPayDefaults.SystemName,
            LimitedToCustomerRoles = limitedToRoles ?? new List<int>(),
            LimitedToStores = limitedToStores ?? new List<int>()
        });
        var paymentPluginManager = new Mock<IPaymentPluginManager>();
        paymentPluginManager.Setup(manager => manager.LoadPluginBySystemNameAsync(GoPayDefaults.SystemName, null, 0)).ReturnsAsync(paymentMethod.Object);
        paymentPluginManager.Setup(manager => manager.GetRestrictedCountryIdsAsync(paymentMethod.Object)).ReturnsAsync(restrictedCountries ?? new List<int>());
        Context.Use(paymentPluginManager.Object);

        var customerService = new Mock<ICustomerService>();
        customerService.Setup(service => service.GetCustomerRoleByIdAsync(3)).ReturnsAsync(new CustomerRole { Id = 3, Name = "Testers" });
        Context.Use(customerService.Object);
    }

    [Test]
    public async Task InactivePaymentOptionIsAProblem()
    {
        PluginIs();
        _paymentSettings.ActivePaymentMethodSystemNames = ["Payments.CheckMoneyOrder"];

        var results = await CheckAsync<PaymentMethodChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Method.Inactive")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.PaymentMethods);
    }

    [Test]
    public async Task ActiveOptionInProductionWithoutLimitsIsOk()
    {
        PluginIs();
        _context.Settings.UseProduction = true;

        ShouldBe(await CheckAsync<PaymentMethodChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Method.Active")));
    }

    [Test]
    public async Task TestEnvironmentOfferedToEveryCustomerIsAWarning()
    {
        PluginIs();

        ShouldBe(await CheckAsync<PaymentMethodChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Method.Active")),
            (GoPayChecklistStatus.Warning, Text("Method.TestForEveryone")));
    }

    [Test]
    public async Task RoleLimitThatNopCommerceIgnoresIsAWarningAndDoesNotKeepCustomersFromTheTestGateway()
    {
        PluginIs(limitedToRoles: [3]);

        var results = await CheckAsync<PaymentMethodChecklistItem>();

        ShouldBe(results,
            (GoPayChecklistStatus.Ok, Text("Method.Active")),
            (GoPayChecklistStatus.Warning, Text("Method.RolesIgnored", "Testers")),
            (GoPayChecklistStatus.Warning, Text("Method.TestForEveryone")));
        results[1].Url.Should().Be(GoPayDefaults.AdminPath.CatalogSettings);
    }

    [Test]
    public async Task RoleLimitWithAccessControlOnKeepsCustomersFromTheTestGateway()
    {
        PluginIs(limitedToRoles: [3], limitedToStores: [1], restrictedCountries: [10, 20]);
        _catalogSettings.IgnoreAcl = false;

        ShouldBe(await CheckAsync<PaymentMethodChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Method.Active")),
            (GoPayChecklistStatus.Ok, Text("Method.LimitedToStores", "Your store name")),
            (GoPayChecklistStatus.Ok, Text("Method.LimitedToRoles", "Testers")),
            (GoPayChecklistStatus.Ok, Text("Method.RestrictedCountries", 2)));
    }

    #endregion

    #region Currencies

    private void ShopHasCurrencies(params (string Code, decimal Rate, bool Published)[] currencies)
    {
        var currencyService = new Mock<ICurrencyService>();
        currencyService.Setup(service => service.GetAllCurrenciesAsync(false, It.IsAny<int>()))
            .ReturnsAsync(currencies.Where(currency => currency.Published).Select(currency => new Currency { CurrencyCode = currency.Code, Rate = currency.Rate }).ToList());
        currencyService.Setup(service => service.GetCurrencyByCodeAsync(It.IsAny<string>()))
            .ReturnsAsync((string code) => currencies.Where(currency => currency.Code == code)
                .Select(currency => new Currency { CurrencyCode = currency.Code, Rate = currency.Rate }).FirstOrDefault());
        Context.Use(currencyService.Object);
    }

    [Test]
    public async Task NoAcceptedCurrencyIsAProblem()
    {
        ShopHasCurrencies(("USD", 1, true));
        _context.Settings.AcceptedCurrencyCodes = [];

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(), (GoPayChecklistStatus.Problem, Text("Currency.NoneAccepted")));
    }

    [Test]
    public async Task AcceptedCurrenciesOfTheShopAreOk()
    {
        ShopHasCurrencies(("USD", 1, true), ("EUR", 0.9M, true));

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Currency.Accepted", "USD, EUR")));
    }

    [Test]
    public async Task AcceptedCurrencyTheShopDoesNotHaveIsAWarning()
    {
        ShopHasCurrencies(("USD", 1, true));

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(), (GoPayChecklistStatus.Warning, Text("Currency.NotInShop", "EUR")));
    }

    [Test]
    public async Task ShopCurrencyThatIsNotAcceptedIsToldWithWhatItsCustomersGet()
    {
        ShopHasCurrencies(("USD", 1, true), ("EUR", 0.9M, true), ("CZK", 22, true));

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Currency.Accepted", "USD, EUR")),
            (GoPayChecklistStatus.Ok, Text("Currency.NotOffered", "CZK")));

        _context.Settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        _context.Settings.FallbackCurrencyCode = "EUR";

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Currency.Accepted", "USD, EUR")),
            (GoPayChecklistStatus.Ok, Text("Currency.ChargedInFallback", "CZK", "EUR")));
    }

    [Test]
    public async Task FallbackCurrencyTheShopDoesNotKnowOrHasNoRateForIsAProblem()
    {
        //the case that hid the payment option silently: fallback CZK in a shop without a CZK currency
        _context.Settings.AcceptedCurrencyCodes = ["CZK"];
        _context.Settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        _context.Settings.FallbackCurrencyCode = "CZK";
        ShopHasCurrencies(("USD", 1, true));

        var results = await CheckAsync<CurrencyChecklistItem>();

        results.Select(result => (result.Status, result.Message)).Should().Contain(new[]
        {
            (GoPayChecklistStatus.Problem, Text("Currency.FallbackNotInShop", "CZK")),
            (GoPayChecklistStatus.Problem, Text("Currency.NobodyCanPay", "USD"))
        });
        results.Single(result => result.Message == Text("Currency.FallbackNotInShop", "CZK")).Url.Should().Be(GoPayDefaults.AdminPath.Currencies);

        ShopHasCurrencies(("USD", 1, true), ("CZK", 0, false));
        (await CheckAsync<CurrencyChecklistItem>()).Select(result => result.Message).Should().Contain(Text("Currency.FallbackNoRate", "CZK"));

        //an unpublished currency with a rate is enough
        ShopHasCurrencies(("USD", 1, true), ("CZK", 22, false));
        (await CheckAsync<CurrencyChecklistItem>()).Should().NotContain(result => result.Status == GoPayChecklistStatus.Problem);
    }

    [Test]
    public async Task FallbackCurrencyThatIsNotAcceptedIsAProblem()
    {
        _context.Settings.AcceptedCurrencyCodes = ["USD"];
        _context.Settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        _context.Settings.FallbackCurrencyCode = "EUR";
        ShopHasCurrencies(("USD", 1, true), ("EUR", 0.9M, true));

        var results = await CheckAsync<CurrencyChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Currency.FallbackNotAccepted", "EUR")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.ConfigurationPart.Currencies);
    }

    [Test]
    public async Task FallbackCurrencyDoesNotHaveToBePublished()
    {
        _context.Settings.AcceptedCurrencyCodes = ["EUR"];
        _context.Settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        _context.Settings.FallbackCurrencyCode = "EUR";
        ShopHasCurrencies(("CZK", 22, true), ("EUR", 1, false));

        ShouldBe(await CheckAsync<CurrencyChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Currency.Accepted", "EUR")),
            (GoPayChecklistStatus.Ok, Text("Currency.ChargedInFallback", "CZK", "EUR")));
    }

    [Test]
    public async Task NoCurrencyOfTheShopAcceptedAndNoFallbackIsAProblem()
    {
        ShopHasCurrencies(("CZK", 22, true), ("PLN", 4, true));

        (await CheckAsync<CurrencyChecklistItem>()).Select(result => (result.Status, result.Message)).Should()
            .Contain((GoPayChecklistStatus.Problem, Text("Currency.NobodyCanPay", "CZK, PLN")));
    }

    #endregion

    #region HTTPS

    [Test]
    public async Task HttpsAddressIsOk()
    {
        ShouldBe(await CheckAsync<HttpsChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Https.Ok")));
    }

    [TestCase(false, GoPayChecklistStatus.Warning)]
    [TestCase(true, GoPayChecklistStatus.Problem)]
    public async Task AddressThatIsNotHttpsIsAProblemInProductionAndAWarningInTest(bool useProduction, GoPayChecklistStatus status)
    {
        _context.Settings.UseProduction = useProduction;
        _context.Stores.Add(new Store { Id = 2, Name = "Second store", Url = "http://second.example.com/" });

        var results = await CheckAsync<HttpsChecklistItem>();

        ShouldBe(results, (status, Text("Https.NotHttps", "Second store", "http://second.example.com/")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.Stores);
    }

    #endregion

    #region Event log task

    private void TaskIs(ScheduleTask task, string type = null)
    {
        _scheduleTaskService.Setup(service => service.GetTaskByTypeAsync(type ?? GoPayDefaults.EventLogTask.Type)).ReturnsAsync(task);
    }

    [Test]
    public async Task MissingOrDisabledTaskIsAProblem()
    {
        ShouldBe(await CheckAsync<EventLogTaskChecklistItem>(), (GoPayChecklistStatus.Problem, Text("Task.Missing", GoPayDefaults.EventLogTask.Name)));

        TaskIs(new ScheduleTask { Name = GoPayDefaults.EventLogTask.Name, Enabled = false, Seconds = 300 });
        var results = await CheckAsync<EventLogTaskChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Problem, Text("Task.Disabled", GoPayDefaults.EventLogTask.Name)));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.ScheduleTasks);
    }

    [Test]
    public async Task TaskThatRanSuccessfullyIsOkWithTheTime()
    {
        var succeeded = DateTime.UtcNow.AddMinutes(-2);
        TaskIs(new ScheduleTask { Name = "Read event log", Enabled = true, Seconds = 300, LastStartUtc = succeeded.AddSeconds(-1), LastEndUtc = succeeded, LastSuccessUtc = succeeded });

        var result = (await CheckAsync<EventLogTaskChecklistItem>()).Should().ContainSingle().Subject;

        result.Status.Should().Be(GoPayChecklistStatus.Ok);
        result.Message.Should().StartWith("The schedule task \"Read event log\" runs; its last successful run was at ");
    }

    [Test]
    public async Task TaskThatNeverSucceededFailedLastOrStoppedRunningIsAWarning()
    {
        TaskIs(new ScheduleTask { Name = "Read event log", Enabled = true, Seconds = 300 });
        ShouldBe(await CheckAsync<EventLogTaskChecklistItem>(), (GoPayChecklistStatus.Warning, Text("Task.NeverSucceeded", "Read event log")));

        var now = DateTime.UtcNow;
        TaskIs(new ScheduleTask { Name = "Read event log", Enabled = true, Seconds = 300, LastSuccessUtc = now.AddMinutes(-10), LastEndUtc = now.AddMinutes(-1) });
        (await CheckAsync<EventLogTaskChecklistItem>()).Should().ContainSingle().Which.Status.Should().Be(GoPayChecklistStatus.Warning);

        TaskIs(new ScheduleTask { Name = "Read event log", Enabled = true, Seconds = 300, LastSuccessUtc = now.AddHours(-2), LastEndUtc = now.AddHours(-2) });
        (await CheckAsync<EventLogTaskChecklistItem>()).Should().ContainSingle().Which.Message.Should().Contain("since then it failed or did not run");
    }

    [Test]
    public async Task ErrorOfTheLastReadOfTheAccountInUseIsShown()
    {
        var now = DateTime.UtcNow;
        TaskIs(new ScheduleTask { Name = "Read event log", Enabled = true, Seconds = 300, LastSuccessUtc = now, LastEndUtc = now });
        await Get<GoPayAccountStateService>().UpdateAsync(false, GO_ID, state => state.EventLogError = "HTTP 500, something failed");

        var results = await CheckAsync<EventLogTaskChecklistItem>();

        results.Should().HaveCount(2);
        results[1].Status.Should().Be(GoPayChecklistStatus.Warning);
        results[1].Message.Should().Be(Text("Task.ReadError", "HTTP 500, something failed"));
    }

    #endregion

    #region Notifications and webhooks

    [Test]
    public async Task NoNotificationIsOkWhileNonePaymentWasPaid()
    {
        ShouldBe(await CheckAsync<SignalsChecklistItem>(),
            (GoPayChecklistStatus.Ok, Text("Signals.NoNotificationYet")),
            (GoPayChecklistStatus.Ok, Text("Signals.NoWebhook")));
    }

    [Test]
    public async Task PaidPaymentsWithoutAnyNotificationAreAWarning()
    {
        await Get<GoPayPaymentRecordService>().InsertAsync(new GoPayPayment
        {
            OrderId = 1,
            StoreId = 1,
            GoPayPaymentId = "300000001",
            GoId = GO_ID,
            AmountInMinorUnits = 100,
            CurrencyCode = "USD",
            Rate = 1,
            OrderNumber = "1",
            State = GoPayDefaults.PaymentState.PAID,
            CreatedOnUtc = DateTime.UtcNow
        });

        var results = await CheckAsync<SignalsChecklistItem>();

        results[0].Status.Should().Be(GoPayChecklistStatus.Warning);
        results[0].Message.Should().Be(Text("Signals.NoNotification", 1));
    }

    [Test]
    public async Task TimesOfTheLastNotificationAndWebhookAreShownAndARefusedWebhookIsAWarning()
    {
        await Get<GoPayAccountStateService>().UpdateAsync(false, GO_ID, state =>
        {
            state.LastNotificationOnUtc = DateTime.UtcNow.AddMinutes(-3);
            state.LastWebhookOnUtc = DateTime.UtcNow.AddMinutes(-2);
            state.LastRefusedWebhookOnUtc = DateTime.UtcNow.AddDays(-1);
            state.LastRefusedWebhookReason = "the signature does not match";
        });

        var results = await CheckAsync<SignalsChecklistItem>();

        results.Select(result => result.Status).Should().Equal(GoPayChecklistStatus.Ok, GoPayChecklistStatus.Ok, GoPayChecklistStatus.Warning);
        results[0].Message.Should().StartWith("The last notification from GoPay arrived at ");
        results[1].Message.Should().StartWith("The last webhook from GoPay arrived at ");
        results[2].Message.Should().EndWith(": the signature does not match");
    }

    #endregion

    #region Auto-cancel, retry

    [Test]
    public async Task AutoCancelThatIsOffOrSkipsThePluginOrHasNoTaskIsOk()
    {
        TaskIs(new ScheduleTask { Enabled = true }, GoPayDefaults.AutoCancelTaskType);
        ShouldBe(await CheckAsync<AutoCancelChecklistItem>(), (GoPayChecklistStatus.Ok, Text("AutoCancel.Ok")));

        _orderSettings = new OrderSettings { AutoCancelEnabled = true, AutoCancelDelay = 30, AutoCancelIgnoredPaymentMethods = [GoPayDefaults.SystemName] };
        ShouldBe(await CheckAsync<AutoCancelChecklistItem>(), (GoPayChecklistStatus.Ok, Text("AutoCancel.Ok")));

        _orderSettings = new OrderSettings { AutoCancelEnabled = true, AutoCancelDelay = 30, AutoCancelIgnoredPaymentMethods = [] };
        TaskIs(new ScheduleTask { Enabled = false }, GoPayDefaults.AutoCancelTaskType);
        ShouldBe(await CheckAsync<AutoCancelChecklistItem>(), (GoPayChecklistStatus.Ok, Text("AutoCancel.Ok")));
    }

    [Test]
    public async Task AutoCancelShorterThanAnHourOrThanTheWaitForABankTransferIsAWarning()
    {
        TaskIs(new ScheduleTask { Enabled = true }, GoPayDefaults.AutoCancelTaskType);

        _orderSettings = new OrderSettings { AutoCancelEnabled = true, AutoCancelDelay = 30, AutoCancelIgnoredPaymentMethods = [] };
        var results = await CheckAsync<AutoCancelChecklistItem>();
        ShouldBe(results, (GoPayChecklistStatus.Warning, Text("AutoCancel.ShorterThanPayment", "Main store", 30)));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.OrderSettings);

        _orderSettings = new OrderSettings { AutoCancelEnabled = true, AutoCancelDelay = 48 * 60, AutoCancelIgnoredPaymentMethods = [] };
        ShouldBe(await CheckAsync<AutoCancelChecklistItem>(), (GoPayChecklistStatus.Warning, Text("AutoCancel.ShorterThanBankTransfer", "Main store", 2880, 7)));

        _orderSettings = new OrderSettings { AutoCancelEnabled = true, AutoCancelDelay = 8 * 24 * 60, AutoCancelIgnoredPaymentMethods = [] };
        ShouldBe(await CheckAsync<AutoCancelChecklistItem>(), (GoPayChecklistStatus.Ok, Text("AutoCancel.Ok")));
    }

    [Test]
    public async Task SwitchedOffRetryOfPaymentsIsAWarning()
    {
        ShouldBe(await CheckAsync<RePostChecklistItem>(), (GoPayChecklistStatus.Ok, Text("RePost.Ok")));

        _paymentSettings.AllowRePostingPayments = false;
        var results = await CheckAsync<RePostChecklistItem>();

        ShouldBe(results, (GoPayChecklistStatus.Warning, Text("RePost.Off")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.RePostSetting);
    }

    #endregion

    #region Alerts, fee

    private void ShopHas(bool template = true, string defaultEmail = "shop@example.com", bool smsProvider = true)
    {
        var messageTemplateService = new Mock<IMessageTemplateService>();
        messageTemplateService.Setup(service => service.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName, null))
            .ReturnsAsync(template ? new List<MessageTemplate> { new() { IsActive = true } } : new List<MessageTemplate> { new() { IsActive = false } });
        Context.Use(messageTemplateService.Object);

        var emailAccountService = new Mock<IEmailAccountService>();
        emailAccountService.Setup(service => service.GetEmailAccountByIdAsync(1)).ReturnsAsync(defaultEmail is null ? null : new EmailAccount { Email = defaultEmail });
        Context.Use(emailAccountService.Object);

        var smsPluginManager = new Mock<ISmsPluginManager>();
        smsPluginManager.Setup(manager => manager.LoadPrimaryPluginAsync(null, It.IsAny<int>())).ReturnsAsync(smsProvider ? new Mock<ISmsProvider>().Object : null);
        Context.Use(smsPluginManager.Object);
    }

    [Test]
    public async Task AlertsThatCanBeSentAreOk()
    {
        ShopHas();
        _context.Settings.AlertSmsEnabled = true;
        _context.Settings.AlertSmsPhoneNumber = "+420123456789";

        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Alerts.Ok")));
    }

    [Test]
    public async Task EmailAlertsWithoutATemplateOrAnAddressAreAWarning()
    {
        ShopHas(template: false);
        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Warning, Text("Alerts.NoTemplate", "GoPay.Alert")));

        ShopHas(defaultEmail: null);
        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Warning, Text("Alerts.NoEmailAddress")));

        _context.Settings.AlertEmailAddress = "alerts@example.com";
        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Alerts.Ok")));
    }

    [Test]
    public async Task SmsAlertsWithoutAnActiveProviderOrANumberAreAWarning()
    {
        ShopHas(smsProvider: false);
        _context.Settings.AlertSmsEnabled = true;
        _context.Settings.AlertSmsPhoneNumber = "+420123456789";

        var results = await CheckAsync<AlertChannelsChecklistItem>();
        ShouldBe(results, (GoPayChecklistStatus.Warning, Text("Alerts.NoSmsProvider")));
        results[0].Url.Should().Be(GoPayDefaults.AdminPath.SmsProviders);

        _context.Settings.AlertSmsPhoneNumber = null;
        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Warning, Text("Alerts.NoPhoneNumber")));
    }

    [Test]
    public async Task AlertsInTheLogOnlyAreSaidSo()
    {
        ShopHas();
        _context.Settings.AlertEmailEnabled = false;

        ShouldBe(await CheckAsync<AlertChannelsChecklistItem>(), (GoPayChecklistStatus.Ok, Text("Alerts.LogOnly")));
    }

    [Test]
    public async Task AlertsRaisedInTheLastSevenDaysAreListed()
    {
        ShouldBe(await CheckAsync<RecentAlertsChecklistItem>(), (GoPayChecklistStatus.Ok, Text("RecentAlerts.None", 7)));

        await Get<GoPayAlertRecordService>().RecordAsync(new GoPayAlert
        {
            AlertKey = "second-payment:1:300000002",
            AlertCode = GoPayDefaults.AlertCode.SECOND_PAYMENT,
            StoreId = 1,
            Message = "A second payment was received."
        }, 1, null, null, TimeSpan.FromHours(24));

        var result = (await CheckAsync<RecentAlertsChecklistItem>()).Should().ContainSingle().Subject;
        result.Status.Should().Be(GoPayChecklistStatus.Warning);
        result.Message.Should().StartWith("Alert raised at ").And.EndWith(" [second-payment]: A second payment was received.");
        result.Url.Should().Be(GoPayDefaults.AdminPath.Log);
    }

    #endregion
}

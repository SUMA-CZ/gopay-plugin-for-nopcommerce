using System.Reflection;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Newtonsoft.Json;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Mvc.Filters;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The configuration page: what is saved, what never leaves the server, how the credentials are checked with GoPay on saving
/// </summary>
[TestFixture]
public class ConfigurationControllerTests : ConfigurationTest
{
    private static string Text(string name, params object[] arguments)
    {
        return string.Format(Texts[$"Plugins.Payments.GoPay.Configuration.{name}"], arguments);
    }

    #region Access

    [Test]
    public void ControllerIsAnAdminControllerWithAntiforgeryValidation()
    {
        var type = typeof(GoPayController);

        type.GetCustomAttribute<AuthorizeAdminAttribute>().Should().NotBeNull();
        type.GetCustomAttribute<AreaAttribute>().RouteValue.Should().Be(AreaNames.ADMIN);
        type.GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>().Should().NotBeNull();
    }

    [Test]
    public void EveryActionRequiresThePermissionToManagePaymentMethods()
    {
        var actions = typeof(GoPayController).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .ToList();

        actions.Should().NotBeEmpty();
        foreach (var action in actions)
        {
            action.GetCustomAttributes<CheckPermissionAttribute>()
                .Should().ContainSingle($"{action.Name} must check the permission")
                .Which.PermissionSystemName.Should().Equal(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS);
        }
    }

    #endregion

    #region Page

    [Test]
    public async Task NewInstallationShowsTheTestEnvironmentAndNoAcceptedCurrency()
    {
        var result = await GetAsync();

        result.ViewName.Should().Be("~/Plugins/Payments.GoPay/Views/Admin/Configure.cshtml");
        var model = result.Model.Should().BeOfType<ConfigurationModel>().Subject;
        model.ActiveStoreScopeConfiguration.Should().Be(0);
        model.UseProduction.Should().BeFalse();
        model.TestEnvironmentActive.Should().BeTrue();
        model.AvailableCurrencies.Select(item => item.Value).Should().Equal("CZK", "EUR", "PLN", "USD", "GBP", "HUF", "RON");
        model.AvailableCurrencies.Should().OnlyContain(item => !item.Selected);
        model.AcceptedCurrencyCodes.Should().BeEmpty();
        model.UnacceptedCurrencyBehaviorId.Should().Be((int)UnacceptedCurrencyBehavior.DoNotOffer);
        model.AvailableUnacceptedCurrencyBehaviors.Select(item => item.Text).Should().Equal(
            Texts["Enums.Nop.Plugin.Payments.GoPay.Domain.UnacceptedCurrencyBehavior.DoNotOffer"],
            Texts["Enums.Nop.Plugin.Payments.GoPay.Domain.UnacceptedCurrencyBehavior.ChargeFallbackCurrency"]);
        model.AvailableFallbackCurrencies.Select(item => item.Value).Should().Equal(string.Empty, "CZK", "EUR", "PLN", "USD", "GBP", "HUF", "RON");
        model.AdditionalFee.Should().Be(decimal.Zero);
        model.DebugLog.Should().BeFalse();
        model.TestClientSecretStored.Should().BeFalse();
        model.ProductionClientSecretStored.Should().BeFalse();
    }

    [Test]
    public async Task PageShowsTheStoredValues()
    {
        await SaveSettingsAsync(new GoPaySettings
        {
            UseProduction = true,
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            AcceptedCurrencyCodes = ["CZK", "EUR"],
            UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR",
            AdditionalFee = 1.5M,
            AdditionalFeePercentage = true,
            DebugLog = true
        });

        var model = (ConfigurationModel)(await GetAsync()).Model;

        model.UseProduction.Should().BeTrue();
        model.TestEnvironmentActive.Should().BeFalse();
        model.TestGoId.Should().Be(GO_ID);
        model.TestClientId.Should().Be(CLIENT_ID);
        model.TestClientSecretStored.Should().BeTrue();
        model.ProductionClientSecretStored.Should().BeFalse();
        model.AcceptedCurrencyCodes.Should().Equal("CZK", "EUR");
        model.AvailableCurrencies.Where(item => item.Selected).Select(item => item.Value).Should().Equal("CZK", "EUR");
        model.UnacceptedCurrencyBehaviorId.Should().Be((int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency);
        model.FallbackCurrencyCode.Should().Be("EUR");
        model.AdditionalFee.Should().Be(1.5M);
        model.AdditionalFeePercentage.Should().BeTrue();
        model.DebugLog.Should().BeTrue();
        Client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never, "opening the page does not contact GoPay");
    }

    #endregion

    #region Saving

    [Test]
    public async Task SavingStoresEveryValueAndRedirectsToThePage()
    {
        var result = await PostAsync(new ConfigurationModel
        {
            UseProduction = true,
            TestGoId = $" {GO_ID} ",
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET,
            AcceptedCurrencyCodes = ["EUR", "CZK", "XXX"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR",
            LogoId = (int)GoPayLogo.None,
            PaymentMethodLogos = ["google-pay", "unknown", "VISA"],
            AlertEmailEnabled = true,
            AlertEmailAddress = " alerts@example.com ",
            AlertSmsEnabled = true,
            AlertSmsPhoneNumber = " +420123456789 ",
            AdditionalFee = 2.5M,
            AdditionalFeePercentage = true,
            DebugLog = true
        });

        result.Should().BeOfType<RedirectToActionResult>().Which.ActionName.Should().Be("Configure");
        Notifications.First().Type.Should().Be(SUCCESS);

        var settings = await GetSettingsAsync();
        settings.UseProduction.Should().BeTrue();
        settings.TestGoId.Should().Be(GO_ID);
        settings.TestClientId.Should().Be(CLIENT_ID);
        settings.TestClientSecret.Should().Be(CLIENT_SECRET);
        settings.ProductionGoId.Should().Be(PRODUCTION_GO_ID);
        settings.ProductionClientId.Should().Be(PRODUCTION_CLIENT_ID);
        settings.ProductionClientSecret.Should().Be(PRODUCTION_CLIENT_SECRET);
        settings.AcceptedCurrencyCodes.Should().Equal(new[] { "CZK", "EUR" }, "only GoPay's currencies are kept, in GoPay's order");
        settings.UnacceptedCurrencyBehavior.Should().Be(UnacceptedCurrencyBehavior.ChargeFallbackCurrency);
        settings.FallbackCurrencyCode.Should().Be("EUR");
        settings.Logo.Should().Be(GoPayLogo.None);
        settings.PaymentMethodLogos.Should().Equal(new[] { GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.GOOGLE_PAY }, "only known logos are kept, in the order they are shown");
        settings.AlertEmailEnabled.Should().BeTrue();
        settings.AlertEmailAddress.Should().Be("alerts@example.com");
        settings.AlertSmsEnabled.Should().BeTrue();
        settings.AlertSmsPhoneNumber.Should().Be("+420123456789");
        settings.AdditionalFee.Should().Be(2.5M);
        settings.AdditionalFeePercentage.Should().BeTrue();
        settings.DebugLog.Should().BeTrue();
    }

    [Test]
    public async Task LogoChoiceIsOfferedAndAnUnknownValueFallsBackToTheNeutralLogo()
    {
        var model = (ConfigurationModel)(await GetAsync()).Model;
        model.AvailableLogos.Select(item => item.Value).Should().Equal("0", "1", "2");
        model.LogoId.Should().Be((int)GoPayLogo.Neutral);

        await PostAsync(new ConfigurationModel { LogoId = 99 });

        (await GetSettingsAsync()).Logo.Should().Be(GoPayLogo.Neutral);
    }

    [Test]
    public async Task PaymentMethodLogosAreOfferedWithTheCardsTickedAndNoneCanBeKept()
    {
        var model = (ConfigurationModel)(await GetAsync()).Model;
        model.AvailablePaymentMethodLogos.Select(item => item.Value).Should().Equal(GoPayPaymentMethodLogo.All);
        model.AvailablePaymentMethodLogos.Where(item => item.Selected).Select(item => item.Value)
            .Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.MASTERCARD);

        //nothing ticked: the browser posts no value
        await PostAsync(new ConfigurationModel());

        (await GetSettingsAsync()).PaymentMethodLogos.Should().BeEmpty("a stored empty choice is not replaced by the default");
        ((ConfigurationModel)(await GetAsync()).Model).AvailablePaymentMethodLogos.Should().NotContain(item => item.Selected);
    }

    [Test]
    public async Task AdvancedPartIsFoldedAwayUntilTheAdminUnfoldsIt()
    {
        var customer = await GetService<Nop.Core.IWorkContext>().GetCurrentCustomerAsync();
        var genericAttributeService = GetService<Nop.Services.Common.IGenericAttributeService>();
        await genericAttributeService.SaveAttributeAsync<string>(customer, GoPayDefaults.HideAdvancedBlockAttribute, null);

        ((ConfigurationModel)(await GetAsync()).Model).HideAdvancedBlock.Should().BeTrue();

        //what nopCommerce's script stores when the admin unfolds the part
        await genericAttributeService.SaveAttributeAsync(customer, GoPayDefaults.HideAdvancedBlockAttribute, false);
        try
        {
            ((ConfigurationModel)(await GetAsync()).Model).HideAdvancedBlock.Should().BeFalse();
        }
        finally
        {
            await genericAttributeService.SaveAttributeAsync<string>(customer, GoPayDefaults.HideAdvancedBlockAttribute, null);
        }
    }

    [Test]
    public async Task AlertSettingsAreShownAsStoredAndEmailAlertsAreOnUntilSwitchedOff()
    {
        //nothing saved yet: e-mail alerts are on by default, SMS alerts are off
        var fresh = (ConfigurationModel)(await GetAsync()).Model;
        fresh.AlertEmailEnabled.Should().BeTrue();
        fresh.AlertEmailAddress.Should().BeNullOrEmpty();
        fresh.AlertSmsEnabled.Should().BeFalse();

        await PostAsync(new ConfigurationModel { AlertEmailEnabled = false, AlertEmailAddress = "alerts@example.com", AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" });

        var model = (ConfigurationModel)(await GetAsync()).Model;
        model.AlertEmailEnabled.Should().BeFalse();
        model.AlertEmailAddress.Should().Be("alerts@example.com");
        model.AlertSmsEnabled.Should().BeTrue();
        model.AlertSmsPhoneNumber.Should().Be("+420123456789");
    }

    [Test]
    public async Task InvalidConfigurationIsNotSavedAndIsShownAgainAsEntered()
    {
        await PostAsync(NewTestEnvironmentModel());
        Notifications.Clear();
        CheckedCredentials.Clear();

        var result = await PostAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = "another client",
            AcceptedCurrencyCodes = ["CZK"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR",
            UseProduction = true
        });

        var view = result.Should().BeOfType<ViewResult>().Subject;
        view.ViewName.Should().Be("~/Plugins/Payments.GoPay/Views/Admin/Configure.cshtml");
        view.ViewData.ModelState.IsValid.Should().BeFalse();
        view.ViewData.ModelState[nameof(ConfigurationModel.FallbackCurrencyCode)].Errors.Should().ContainSingle();

        var model = (ConfigurationModel)view.Model;
        model.TestClientId.Should().Be("another client");
        model.AcceptedCurrencyCodes.Should().Equal("CZK");
        model.AvailableCurrencies.Where(item => item.Selected).Select(item => item.Value).Should().Equal("CZK");
        model.FallbackCurrencyCode.Should().Be("EUR");
        model.UseProduction.Should().BeTrue();
        model.TestEnvironmentActive.Should().BeTrue("the notice follows what is stored, not what was entered");
        model.TestClientSecretStored.Should().BeTrue();

        var settings = await GetSettingsAsync();
        settings.TestClientId.Should().Be(CLIENT_ID);
        settings.AcceptedCurrencyCodes.Should().BeEmpty();
        settings.UseProduction.Should().BeFalse();
        Notifications.Should().BeEmpty();
        CheckedCredentials.Should().BeEmpty("nothing was saved, so nothing is checked");
    }

    #endregion

    #region Client Secret

    [Test]
    public async Task EmptyClientSecretKeepsTheStoredOne()
    {
        await PostAsync(NewTestEnvironmentModel());
        CheckedCredentials.Clear();

        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = "another client", TestClientSecret = null, DebugLog = true });

        var settings = await GetSettingsAsync();
        settings.TestClientId.Should().Be("another client");
        settings.TestClientSecret.Should().Be(CLIENT_SECRET);
        settings.DebugLog.Should().BeTrue();
        CheckedCredentials.Should().ContainSingle().Which.ClientSecret.Should().Be(CLIENT_SECRET, "the stored Client Secret is the one checked with GoPay");
    }

    [Test]
    public async Task ClientSecretOfBlanksKeepsTheStoredOne()
    {
        await PostAsync(NewTestEnvironmentModel());

        await PostAsync(NewTestEnvironmentModel("   "));

        (await GetSettingsAsync()).TestClientSecret.Should().Be(CLIENT_SECRET);
    }

    [Test]
    public async Task EnteredClientSecretReplacesTheStoredOne()
    {
        await PostAsync(NewTestEnvironmentModel());

        await PostAsync(NewTestEnvironmentModel("cs_new"));

        (await GetSettingsAsync()).TestClientSecret.Should().Be("cs_new");
        CheckedCredentials.Last().ClientSecret.Should().Be("cs_new");
    }

    [Test]
    public async Task ClientSecretsOfTheTwoEnvironmentsAreKeptSeparately()
    {
        await PostAsync(NewTestEnvironmentModel());

        await PostAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET
        });

        var settings = await GetSettingsAsync();
        settings.TestClientSecret.Should().Be(CLIENT_SECRET);
        settings.ProductionClientSecret.Should().Be(PRODUCTION_CLIENT_SECRET);
    }

    [Test]
    public async Task EmptyingTheGoIdAndTheClientIdRemovesTheClientSecretToo()
    {
        await PostAsync(NewTestEnvironmentModel());
        CheckedCredentials.Clear();

        var result = await PostAsync(new ConfigurationModel());

        result.Should().BeOfType<RedirectToActionResult>();
        var settings = await GetSettingsAsync();
        settings.TestGoId.Should().BeNullOrEmpty();
        settings.TestClientId.Should().BeNullOrEmpty();
        settings.TestClientSecret.Should().BeNullOrEmpty();
        CheckedCredentials.Should().BeEmpty("there are no credentials to check");
    }

    [Test]
    public async Task StoredClientSecretIsInNoModelThePageReceives()
    {
        await SaveSettingsAsync(new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET
        });

        var result = await GetAsync();

        var model = (ConfigurationModel)result.Model;
        model.TestClientSecret.Should().BeNull();
        model.ProductionClientSecret.Should().BeNull();
        model.TestClientSecretStored.Should().BeTrue();
        model.ProductionClientSecretStored.Should().BeTrue();
        GetEverythingTheViewReceives(result).Should().NotContain(CLIENT_SECRET).And.NotContain(PRODUCTION_CLIENT_SECRET);
    }

    [Test]
    public async Task NeitherTheStoredNorThePostedClientSecretIsSentBackWithARejectedForm()
    {
        await PostAsync(NewTestEnvironmentModel());

        //the Client ID is missing, so the page comes back
        var result = await PostAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientSecret = "cs_typed_test",
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = "cs_typed_production"
        });

        var view = result.Should().BeOfType<ViewResult>().Subject;
        var model = (ConfigurationModel)view.Model;
        model.TestClientSecret.Should().BeNull();
        model.ProductionClientSecret.Should().BeNull();
        model.ProductionGoId.Should().Be(PRODUCTION_GO_ID);
        view.ViewData.ModelState[nameof(ConfigurationModel.TestClientId)].Errors.Should().ContainSingle();
        GetEverythingTheViewReceives(view).Should().NotContain(CLIENT_SECRET).And.NotContain("cs_typed_test").And.NotContain("cs_typed_production");
        (await GetSettingsAsync()).TestClientSecret.Should().Be(CLIENT_SECRET, "nothing of a rejected form is saved");
    }

    [Test]
    public async Task SuccessfulSaveAnswersWithARedirectThatCarriesNoForm()
    {
        var result = await PostAsync(NewTestEnvironmentModel());

        result.Should().BeOfType<RedirectToActionResult>();
        Notifications.Select(notification => notification.Message).Should().NotContain(message => message.Contains(CLIENT_SECRET));
    }

    /// <summary>
    /// The model, the posted values kept for re-display and the view data, as one text
    /// </summary>
    private static string GetEverythingTheViewReceives(ViewResult view)
    {
        var modelState = view.ViewData.ModelState.Select(entry => new { entry.Key, entry.Value.AttemptedValue, entry.Value.RawValue });

        return JsonConvert.SerializeObject(new { view.Model, ModelState = modelState, ViewData = view.ViewData.ToDictionary(item => item.Key, item => item.Value) });
    }

    #endregion

    #region Credentials check

    [Test]
    public async Task AcceptedCredentialsAreRecordedForTheAccountAndReported()
    {
        await PostAsync(NewTestEnvironmentModel());

        var credentials = CheckedCredentials.Should().ContainSingle().Subject;
        credentials.IsProduction.Should().BeFalse();
        credentials.GoId.Should().Be(GO_ID);
        credentials.ClientId.Should().Be(CLIENT_ID);
        credentials.ClientSecret.Should().Be(CLIENT_SECRET);
        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Notifications.Should().HaveCount(2);
        Notifications.Last().Type.Should().Be(SUCCESS);
        Notifications.Last().Message.Should().Be(Text("Credentials.Accepted", Text("Connection.Test")));
    }

    [Test]
    public async Task RejectedCredentialsAreSavedButMarkedAsNotAccepted()
    {
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials");

        var result = await PostAsync(NewTestEnvironmentModel("cs_wrong"));

        result.Should().BeOfType<RedirectToActionResult>();
        var settings = await GetSettingsAsync();
        settings.TestGoId.Should().Be(GO_ID);
        settings.TestClientId.Should().Be(CLIENT_ID);
        settings.TestClientSecret.Should().Be("cs_wrong");
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, UNAUTHORIZED, Wrong credentials"), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);

        Notifications.Should().HaveCount(2);
        Notifications.First().Type.Should().Be(SUCCESS, "the configuration itself was saved");
        var (type, message) = Notifications.Last();
        type.Should().Be(ERROR);
        message.Should().Be(Text("Credentials.WrongClient", Text("Connection.Test"), "HTTP 401, UNAUTHORIZED, Wrong credentials"));
        message.Should().StartWith("Test environment: GoPay rejected the credentials").And.EndWith("GoPay: HTTP 401, UNAUTHORIZED, Wrong credentials");
        message.Should().NotContain("cs_wrong");
    }

    [TestCase(403, "FORBIDDEN", "Credentials.Failed")]
    [TestCase(404, "NOT_FOUND", "Credentials.Failed")]
    [TestCase(400, "BAD_REQUEST", "Credentials.Failed")]
    public async Task ReasonOfTheRejectionIsToldWithGoPaysOwnAnswer(int? statusCode, string error, string textName)
    {
        GoPayRejects(statusCode, error, "GoPay's message");
        var goPayDetails = $"HTTP {statusCode}, {error}, GoPay's message";

        await PostAsync(NewTestEnvironmentModel());

        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(false, GO_ID, goPayDetails), Times.Once);
        Notifications.Last().Type.Should().Be(ERROR);
        Notifications.Last().Message.Should().Be(Text(textName, Text("Connection.Test"), goPayDetails));
    }

    [TestCase(500, "INTERNAL_SERVER_ERROR", "Credentials.Failed")]
    [TestCase(null, null, "Credentials.Unreachable")]
    public async Task NewCredentialsGoPayGaveNoVerdictOnAreNotMarkedAsRejected(int? statusCode, string error, string textName)
    {
        GoPayRejects(statusCode, error, "GoPay's message");
        var goPayDetails = statusCode is null ? "No answer from GoPay within 10 s" : $"HTTP {statusCode}, {error}, GoPay's message";

        await PostAsync(NewTestEnvironmentModel());

        //the event-log task leaves a rejected account alone; an account nobody could ask GoPay about must stay with it
        AccountStateService.Verify(service => service.SetCredentialsNotCheckedAsync(false, GO_ID, goPayDetails), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Notifications.Last().Type.Should().Be(WARNING);
        Notifications.Last().Message.Should().Be(Text(textName, Text("Connection.Test"), goPayDetails));
    }

    [Test]
    public async Task GoIdThatGoPayRefusesForTheCredentialsIsToldAsSuchWithGoPaysOwnAnswer()
    {
        //what the sandbox answers to a GoID the Client ID and the Client Secret do not belong to
        GoPayAnswers(new GoPayCredentialsCheckResult
        {
            GrantedScopes = GoPayDefaults.Scopes,
            GoIdChecked = true,
            GoIdRejected = true,
            Error = new GoPayApiException("GoPay answered HTTP 404", 404, "NOT_FOUND", $"Eshop not found: {GO_ID}")
        });
        var goPayDetails = $"HTTP 404, NOT_FOUND, Eshop not found: {GO_ID}";

        await PostAsync(NewTestEnvironmentModel());

        (await GetSettingsAsync()).TestGoId.Should().Be(GO_ID, "rejected credentials stay saved");
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(false, GO_ID, goPayDetails), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        var (type, message) = Notifications.Last();
        type.Should().Be(ERROR);
        message.Should().Be(Text("Credentials.GoIdNotUsable", Text("Connection.Test"), goPayDetails));
        message.Should().StartWith("Test environment: The GoID is not usable with these credentials").And.EndWith($"GoPay: {goPayDetails}");
    }

    [Test]
    public async Task GoIdRefusalIsNotToldForAWrongClientSecret()
    {
        GoPayRejects(401, "UNAUTHORIZED", "Invalid client_id or client_secret");

        await PostAsync(NewTestEnvironmentModel());

        Notifications.Should().NotContain(notification => notification.Message.Contains("GoID is not usable"));
    }

    [Test]
    public async Task EachEnvironmentIsCheckedOnItsOwn()
    {
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials", isProduction: true);

        await PostAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET
        });

        CheckedCredentials.Select(credentials => credentials.AccountKey).Should().Equal($"test:{GO_ID}", $"production:{PRODUCTION_GO_ID}");
        CheckedCredentials.Last().ClientSecret.Should().Be(PRODUCTION_CLIENT_SECRET);
        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(false, GO_ID, It.IsAny<string>()), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(true, PRODUCTION_GO_ID, It.IsAny<string>()), Times.Once);
        Notifications.Select(notification => notification.Type).Should().Equal(SUCCESS, SUCCESS, ERROR);
        Notifications.Last().Message.Should().StartWith($"{Text("Connection.Production")}:");
    }

    [Test]
    public async Task NothingIsCheckedWhileNoCredentialsAreFilledIn()
    {
        await PostAsync(new ConfigurationModel { AcceptedCurrencyCodes = ["CZK"] });

        CheckedCredentials.Should().BeEmpty();
        AccountStateService.VerifyNoOtherCalls();
        Notifications.Should().ContainSingle().Which.Type.Should().Be(SUCCESS);
    }

    [Test]
    public async Task CredentialsAreCheckedAgainOnEverySave()
    {
        await PostAsync(NewTestEnvironmentModel());

        //a save that leaves the credentials alone
        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID, DebugLog = true });

        CheckedCredentials.Should().HaveCount(2);
        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes), Times.Exactly(2));
    }

    [TestCase(null)]
    [TestCase(500)]
    public async Task AcceptedCredentialsThatDidNotChangeStayAcceptedWhenGoPayGivesNoVerdict(int? statusCode)
    {
        await PostAsync(NewTestEnvironmentModel());
        AccountStateService.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ReturnsAsync(true);
        Notifications.Clear();
        GoPayRejects(statusCode, statusCode is null ? null : "INTERNAL_SERVER_ERROR");

        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID, DebugLog = true });

        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Notifications.Last().Type.Should().Be(WARNING);
        Notifications.Last().Message.Should().StartWith(Text("Credentials.NotChecked", Text("Connection.Test"), string.Empty));
    }

    [Test]
    public async Task ChangedCredentialsAreNotAcceptedWhenGoPayGivesNoVerdict()
    {
        await PostAsync(NewTestEnvironmentModel());
        AccountStateService.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ReturnsAsync(true);
        GoPayRejects(null);

        await PostAsync(NewTestEnvironmentModel("cs_new"));

        //not accepted, and not rejected either: only a refusal of GoPay is a rejection
        AccountStateService.Verify(service => service.SetCredentialsNotCheckedAsync(false, GO_ID, "No answer from GoPay within 10 s"), Times.Once);
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Notifications.Last().Type.Should().Be(WARNING);
    }

    [Test]
    public async Task UnchangedCredentialsThatGoPayNowRejectsAreMarkedAsNotAccepted()
    {
        await PostAsync(NewTestEnvironmentModel());
        AccountStateService.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ReturnsAsync(true);
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials");

        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID });

        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, UNAUTHORIZED, Wrong credentials"), Times.Once);
    }

    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public async Task RejectionOfCredentialsThatWorkedUntilNowIsAlertedWhenItIsNews(bool news, int alertCount)
    {
        var alerts = new List<string>();
        Context.Mock<GoPayAlertService>().Setup(service => service.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>()))
            .Callback((string code, GoPayAlertContext _) => alerts.Add(code))
            .Returns(Task.CompletedTask);
        await PostAsync(NewTestEnvironmentModel());
        AccountStateService.Setup(service => service.SetCredentialsRejectedAsync(false, GO_ID, It.IsAny<string>())).ReturnsAsync(news);
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials");

        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID });

        alerts.Should().Equal(Enumerable.Repeat(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, alertCount));
    }

    [Test]
    public async Task RejectionOfNewlyEnteredCredentialsIsToldOnThePageOnly()
    {
        var alertService = Context.Mock<GoPayAlertService>();
        AccountStateService.Setup(service => service.SetCredentialsRejectedAsync(false, GO_ID, It.IsAny<string>())).ReturnsAsync(true);
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials");

        await PostAsync(NewTestEnvironmentModel());

        alertService.Verify(service => service.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>()), Times.Never);
    }

    [TestCase(null)]
    [TestCase(429)]
    public async Task RejectedCredentialsThatDidNotChangeStayRejectedWhenGoPayGivesNoVerdict(int? statusCode)
    {
        await PostAsync(NewTestEnvironmentModel());
        AccountStateService.Setup(service => service.AreCredentialsRejectedAsync(false, GO_ID)).ReturnsAsync(true);
        GoPayRejects(statusCode);

        await PostAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID });

        //otherwise the next rejection would be news and would be alerted again
        AccountStateService.Verify(service => service.SetCredentialsNotCheckedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        Notifications.Last().Type.Should().Be(WARNING);
    }

    [TestCase(200)]
    [TestCase(302)]
    [TestCase(408)]
    [TestCase(429)]
    public async Task AnswerThatIsNoRefusalIsNotARejection(int statusCode)
    {
        GoPayRejects(statusCode);

        await PostAsync(NewTestEnvironmentModel());

        AccountStateService.Verify(service => service.SetCredentialsRejectedAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<string>()), Times.Never);
        AccountStateService.Verify(service => service.SetCredentialsNotCheckedAsync(false, GO_ID, It.IsAny<string>()), Times.Once);
        Notifications.Last().Type.Should().Be(WARNING);
    }

    [Test]
    public async Task ScopesThatGoPayDidNotGrantAreReported()
    {
        GoPayAnswers(new GoPayCredentialsCheckResult
        {
            Accepted = true,
            GrantedScopes = "payment:read payment:write",
            MissingScopes = ["event:read", "shared:read"]
        });

        await PostAsync(NewTestEnvironmentModel());

        AccountStateService.Verify(service => service.SetCredentialsAcceptedAsync(false, GO_ID, "payment:read payment:write"), Times.Once);
        Notifications.Select(notification => notification.Type).Should().Equal(SUCCESS, SUCCESS, WARNING);
        Notifications.Last().Message.Should().Be(Text("Credentials.MissingScopes", Text("Connection.Test"), "event:read, shared:read"));
    }

    #endregion

    #region Stores

    [Test]
    public async Task ValueOverriddenForAStoreIsSavedForThatStoreAndReadBack()
    {
        await PostAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            AcceptedCurrencyCodes = ["CZK"],
            AdditionalFee = 1M
        });
        CheckedCredentials.Clear();

        //with a store selected the page posts only what is overridden: the other inputs are disabled
        SelectStoreScope(1);
        await PostAsync(new ConfigurationModel
        {
            UseProduction = true,
            UseProduction_OverrideForStore = true,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionGoId_OverrideForStore = true,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientId_OverrideForStore = true,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET,
            ProductionClientSecret_OverrideForStore = true,
            AcceptedCurrencyCodes = ["EUR", "PLN"],
            AcceptedCurrencyCodes_OverrideForStore = true
        });

        var sharedSettings = await GetSettingsAsync();
        sharedSettings.UseProduction.Should().BeFalse();
        sharedSettings.ProductionGoId.Should().BeNullOrEmpty();
        sharedSettings.ProductionClientSecret.Should().BeNullOrEmpty();
        sharedSettings.AcceptedCurrencyCodes.Should().Equal("CZK");

        var storeSettings = await GetSettingsAsync(1);
        storeSettings.UseProduction.Should().BeTrue();
        storeSettings.ProductionGoId.Should().Be(PRODUCTION_GO_ID);
        storeSettings.ProductionClientSecret.Should().Be(PRODUCTION_CLIENT_SECRET);
        storeSettings.AcceptedCurrencyCodes.Should().Equal("EUR", "PLN");
        storeSettings.TestGoId.Should().Be(GO_ID, "a value that is not overridden is the shared one");
        storeSettings.TestClientSecret.Should().Be(CLIENT_SECRET);
        storeSettings.AdditionalFee.Should().Be(1M);

        (await GetSettingsAsync(2)).UseProduction.Should().BeFalse("another store keeps the shared values");
        CheckedCredentials.Select(credentials => credentials.AccountKey).Should().Equal($"test:{GO_ID}", $"production:{PRODUCTION_GO_ID}");

        var model = (ConfigurationModel)(await GetAsync()).Model;
        model.ActiveStoreScopeConfiguration.Should().Be(1);
        model.UseProduction.Should().BeTrue();
        model.UseProduction_OverrideForStore.Should().BeTrue();
        model.TestEnvironmentActive.Should().BeFalse();
        model.ProductionGoId_OverrideForStore.Should().BeTrue();
        model.ProductionClientId_OverrideForStore.Should().BeTrue();
        model.ProductionClientSecret_OverrideForStore.Should().BeTrue();
        model.ProductionClientSecretStored.Should().BeTrue();
        model.AcceptedCurrencyCodes_OverrideForStore.Should().BeTrue();
        model.AcceptedCurrencyCodes.Should().Equal("EUR", "PLN");
        model.TestGoId.Should().Be(GO_ID);
        model.TestGoId_OverrideForStore.Should().BeFalse();
        model.TestClientSecret_OverrideForStore.Should().BeFalse();
        model.AdditionalFee_OverrideForStore.Should().BeFalse();
        model.DebugLog_OverrideForStore.Should().BeFalse();

        SelectStoreScope(0);
        model = (ConfigurationModel)(await GetAsync()).Model;
        model.UseProduction.Should().BeFalse();
        model.UseProduction_OverrideForStore.Should().BeFalse();
        model.AcceptedCurrencyCodes.Should().Equal("CZK");
    }

    [Test]
    public async Task OverrideThatIsSwitchedOffGivesTheStoreTheSharedValueAgain()
    {
        await PostAsync(new ConfigurationModel { AcceptedCurrencyCodes = ["CZK"], AdditionalFee = 1M });
        SelectStoreScope(1);
        await PostAsync(new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["EUR"],
            AcceptedCurrencyCodes_OverrideForStore = true,
            AdditionalFee = 3M,
            AdditionalFee_OverrideForStore = true
        });
        (await GetSettingsAsync(1)).AdditionalFee.Should().Be(3M);

        await PostAsync(new ConfigurationModel { AcceptedCurrencyCodes = ["EUR"], AcceptedCurrencyCodes_OverrideForStore = true });

        var storeSettings = await GetSettingsAsync(1);
        storeSettings.AdditionalFee.Should().Be(1M);
        storeSettings.AcceptedCurrencyCodes.Should().Equal("EUR");
        ((ConfigurationModel)(await GetAsync()).Model).AdditionalFee_OverrideForStore.Should().BeFalse();
    }

    [Test]
    public async Task EmptyClientSecretOverriddenForAStoreKeepsTheOneTheStoreUses()
    {
        await PostAsync(NewTestEnvironmentModel());
        SelectStoreScope(1);

        await PostAsync(new ConfigurationModel
        {
            TestClientId = "client of the store",
            TestClientId_OverrideForStore = true,
            TestClientSecret_OverrideForStore = true
        });

        var storeSettings = await GetSettingsAsync(1);
        storeSettings.TestGoId.Should().Be(GO_ID);
        storeSettings.TestClientId.Should().Be("client of the store");
        storeSettings.TestClientSecret.Should().Be(CLIENT_SECRET);
        (await GetSettingsAsync()).TestClientId.Should().Be(CLIENT_ID);
    }

    #endregion
}

using AwesomeAssertions;
using FluentValidation.Results;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Validators;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The rules of the configuration page. They are applied to the settings as they would be saved,
/// so the stored Client Secret and, with a store selected, the shared values count
/// </summary>
[TestFixture]
public class ConfigurationValidatorTests : ConfigurationTest
{
    private async Task<ValidationResult> ValidateAsync(ConfigurationModel model)
    {
        return await Context.Create<ConfigurationValidator>().ValidateAsync(model);
    }

    private static string Text(string name)
    {
        return Texts[$"Plugins.Payments.GoPay.Fields.{name}"];
    }

    private static void ShouldFail(ValidationResult result, params (string PropertyName, string Message)[] failures)
    {
        result.Errors.Select(failure => (failure.PropertyName, failure.ErrorMessage)).Should().BeEquivalentTo(failures);
    }

    [Test]
    public async Task EmptyConfigurationIsValid()
    {
        (await ValidateAsync(new ConfigurationModel())).IsValid.Should().BeTrue();
    }

    [Test]
    public async Task CompleteConfigurationIsValid()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET,
            AcceptedCurrencyCodes = ["CZK", "EUR"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR",
            AdditionalFee = 10M,
            AdditionalFeePercentage = true
        });

        result.IsValid.Should().BeTrue();
    }

    #region Alerts

    [TestCase("alerts@example.com")]
    [TestCase(null)]
    [TestCase("")]
    public async Task AlertEmailAddressIsAnAddressOrEmpty(string address)
    {
        (await ValidateAsync(new ConfigurationModel { AlertEmailEnabled = true, AlertEmailAddress = address })).IsValid.Should().BeTrue();
    }

    [Test]
    public async Task AlertEmailAddressThatIsNotAnAddressIsRefused()
    {
        var result = await ValidateAsync(new ConfigurationModel { AlertEmailAddress = "alerts at example" });

        ShouldFail(result, (nameof(ConfigurationModel.AlertEmailAddress), Text("AlertEmailAddress.Invalid")));
    }

    [Test]
    public async Task SmsAlertsNeedAPhoneNumber()
    {
        ShouldFail(await ValidateAsync(new ConfigurationModel { AlertSmsEnabled = true }),
            (nameof(ConfigurationModel.AlertSmsPhoneNumber), Text("AlertSmsPhoneNumber.Required")));

        (await ValidateAsync(new ConfigurationModel { AlertSmsEnabled = true, AlertSmsPhoneNumber = "+420123456789" })).IsValid.Should().BeTrue();
        (await ValidateAsync(new ConfigurationModel { AlertSmsEnabled = false })).IsValid.Should().BeTrue();
    }

    #endregion

    #region Additional fee

    [TestCase(0)]
    [TestCase(0.01)]
    [TestCase(150)]
    public async Task AdditionalFeeOfZeroOrMoreIsValid(decimal additionalFee)
    {
        (await ValidateAsync(new ConfigurationModel { AdditionalFee = additionalFee, AdditionalFeePercentage = true })).IsValid.Should().BeTrue();
    }

    [Test]
    public async Task AdditionalFeeMustNotBeNegative()
    {
        var result = await ValidateAsync(new ConfigurationModel { AdditionalFee = -0.01M });

        ShouldFail(result, (nameof(ConfigurationModel.AdditionalFee), Text("AdditionalFee.NotNegative")));
    }

    #endregion

    #region Credentials

    [Test]
    public async Task EnvironmentThatIsStartedMustBeFilledInCompletely()
    {
        var result = await ValidateAsync(new ConfigurationModel { TestGoId = GO_ID });

        ShouldFail(result,
            (nameof(ConfigurationModel.TestClientId), Text("ClientId.Required")),
            (nameof(ConfigurationModel.TestClientSecret), Text("ClientSecret.Required")));
    }

    [Test]
    public async Task EachEnvironmentIsJudgedOnItsOwn()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET
        });

        ShouldFail(result, (nameof(ConfigurationModel.ProductionGoId), Text("GoId.Required")));
    }

    [Test]
    public async Task ClientSecretAloneAsksForTheRest()
    {
        var result = await ValidateAsync(new ConfigurationModel { ProductionClientSecret = PRODUCTION_CLIENT_SECRET });

        ShouldFail(result,
            (nameof(ConfigurationModel.ProductionGoId), Text("GoId.Required")),
            (nameof(ConfigurationModel.ProductionClientId), Text("ClientId.Required")));
    }

    [Test]
    public async Task StoredClientSecretCountsWhenTheFieldIsLeftEmpty()
    {
        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = CLIENT_ID, TestClientSecret = CLIENT_SECRET });

        (await ValidateAsync(new ConfigurationModel { TestGoId = GO_ID, TestClientId = "another client" })).IsValid.Should().BeTrue();
        ShouldFail(await ValidateAsync(new ConfigurationModel { TestGoId = GO_ID }),
            (nameof(ConfigurationModel.TestClientId), Text("ClientId.Required")));
        (await ValidateAsync(new ConfigurationModel())).IsValid.Should().BeTrue("emptying the GoID and the Client ID removes the credentials of the environment");
    }

    [TestCase("81234 56789")]
    [TestCase("GO8123456789")]
    [TestCase("8123456789x")]
    public async Task GoIdConsistsOfDigits(string goId)
    {
        var result = await ValidateAsync(new ConfigurationModel { TestGoId = goId, TestClientId = CLIENT_ID, TestClientSecret = CLIENT_SECRET });

        ShouldFail(result, (nameof(ConfigurationModel.TestGoId), Text("GoId.Invalid")));
    }

    [Test]
    public async Task BlanksAroundTheGoIdAreIgnored()
    {
        (await ValidateAsync(new ConfigurationModel { TestGoId = $" {GO_ID} ", TestClientId = CLIENT_ID, TestClientSecret = CLIENT_SECRET })).IsValid.Should().BeTrue();
    }

    #endregion

    #region Currencies

    [Test]
    public async Task FallbackCurrencyMustBeAnAcceptedCurrency()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["CZK", "PLN"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR"
        });

        ShouldFail(result, (nameof(ConfigurationModel.FallbackCurrencyCode), Text("FallbackCurrency.NotAccepted")));
    }

    [Test]
    public async Task FallbackCurrencyMustBeChosenWhenItIsToBeCharged()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["CZK"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency
        });

        ShouldFail(result, (nameof(ConfigurationModel.FallbackCurrencyCode), Text("FallbackCurrency.Required")));
    }

    [Test]
    public async Task FallbackCurrencyIsNotJudgedWhileItIsNotUsed()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["CZK"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.DoNotOffer,
            FallbackCurrencyCode = "EUR"
        });

        result.IsValid.Should().BeTrue();
    }

    [Test]
    public async Task CurrencyThatGoPayCannotChargeIsNotAnAcceptedCurrency()
    {
        var result = await ValidateAsync(new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["CHF"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "CHF"
        });

        ShouldFail(result, (nameof(ConfigurationModel.FallbackCurrencyCode), Text("FallbackCurrency.NotAccepted")));
    }

    #endregion

    #region Stores

    [Test]
    public async Task WithAStoreSelectedTheValuesThatAreNotOverriddenAreTheSharedOnes()
    {
        await SaveSettingsAsync(new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            AcceptedCurrencyCodes = ["EUR"]
        });
        SelectStoreScope(1);

        //the store overrides the behaviour and the fallback currency; the accepted currencies are the shared ones
        var model = new ConfigurationModel
        {
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            UnacceptedCurrencyBehaviorId_OverrideForStore = true,
            FallbackCurrencyCode = "EUR",
            FallbackCurrencyCode_OverrideForStore = true
        };
        (await ValidateAsync(model)).IsValid.Should().BeTrue();

        ShouldFail(await ValidateAsync(model with { FallbackCurrencyCode = "CZK" }),
            (nameof(ConfigurationModel.FallbackCurrencyCode), Text("FallbackCurrency.NotAccepted")));

        //the store overrides the Client ID with nothing: the shared GoID and Client Secret still make the environment a started one
        ShouldFail(await ValidateAsync(new ConfigurationModel { TestClientId_OverrideForStore = true }),
            (nameof(ConfigurationModel.TestClientId), Text("ClientId.Required")));
    }

    #endregion
}

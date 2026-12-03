using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The quick setup (QS-1 to QS-4): six steps that save through the code of the configuration page,
/// can be left at any step, start from the current values and add no setting of their own
/// </summary>
[TestFixture]
public class QuickSetupTests : ConfigurationTest
{
    private const string VIEW = "~/Plugins/Payments.GoPay/Views/Admin/QuickSetup.cshtml";

    private async Task<QuickSetupModel> OpenAsync(int step)
    {
        var result = (ViewResult)await Context.Create<GoPayController>().QuickSetup(step);
        result.ViewName.Should().Be(VIEW);

        return (QuickSetupModel)result.Model;
    }

    private async Task<IActionResult> SaveAsync(int step, ConfigurationModel configuration)
    {
        return await Context.Create<GoPayController>().QuickSetupSave(new QuickSetupModel { Step = step, Configuration = configuration });
    }

    private static void ShouldGoTo(IActionResult result, int step)
    {
        var redirect = result.Should().BeOfType<RedirectToActionResult>().Subject;
        redirect.ActionName.Should().Be("QuickSetup");
        redirect.RouteValues["step"].Should().Be(step);
    }

    private void CredentialsAreAccepted(bool accepted = true)
    {
        AccountStateService.Setup(service => service.AreCredentialsAcceptedAsync(false, GO_ID)).ReturnsAsync(accepted);
    }

    [Test]
    public async Task EveryStepOpensAndAStepOutOfRangeIsTheNearestOne()
    {
        for (var step = 1; step <= 6; step++)
        {
            var model = await OpenAsync(step);
            model.Step.Should().Be(step);
            model.StepCount.Should().Be(6);
            (model.Checklist is not null).Should().Be(step == 6, "the checklist is the result of the setup");
        }

        (await OpenAsync(0)).Step.Should().Be(1);
        (await OpenAsync(99)).Step.Should().Be(6);
    }

    [Test]
    public async Task FirstStepSavesTheCredentialsAndGoesOnOnceGoPayAcceptsThem()
    {
        CredentialsAreAccepted();

        var result = await SaveAsync(1, NewTestEnvironmentModel());

        ShouldGoTo(result, 2);
        var settings = await GetSettingsAsync();
        settings.TestGoId.Should().Be(GO_ID);
        settings.TestClientId.Should().Be(CLIENT_ID);
        settings.TestClientSecret.Should().Be(CLIENT_SECRET);
        CheckedCredentials.Should().ContainSingle("saving checks the credentials with GoPay, as the configuration page does");
    }

    [Test]
    public async Task FirstStepStaysWhileGoPayDoesNotAcceptTheCredentials()
    {
        GoPayRejects(401, "UNAUTHORIZED", "Wrong credentials");
        CredentialsAreAccepted(false);

        var result = await SaveAsync(1, NewTestEnvironmentModel());

        ShouldGoTo(result, 1);
        (await GetSettingsAsync()).TestGoId.Should().Be(GO_ID, "rejected credentials stay saved");
        Notifications.Should().Contain(notification => notification.Type == ERROR);
    }

    [Test]
    public async Task FirstStepWithoutCredentialsOfTheEnvironmentInUseStays()
    {
        var result = await SaveAsync(1, new ConfigurationModel());

        ShouldGoTo(result, 1);
        Notifications.Last().Should().Be((WARNING, Texts["Plugins.Payments.GoPay.QuickSetup.Credentials.Missing"]));
    }

    [Test]
    public async Task InvalidStepIsShownAgainAndNothingIsSaved()
    {
        var result = await SaveAsync(1, new ConfigurationModel { TestGoId = "not a number", TestClientId = CLIENT_ID, TestClientSecret = CLIENT_SECRET });

        var view = result.Should().BeOfType<ViewResult>().Subject;
        view.ViewName.Should().Be(VIEW);
        var model = (QuickSetupModel)view.Model;
        model.Step.Should().Be(1);
        model.Configuration.TestGoId.Should().Be("not a number");
        model.Configuration.TestClientSecret.Should().BeNull("a typed Client Secret is never sent back");
        view.ViewData.ModelState.Keys.Should().Contain("Configuration.TestGoId");
        (await GetSettingsAsync()).TestGoId.Should().BeNullOrEmpty();
    }

    [Test]
    public async Task EachStepSavesOnlyItsOwnValuesAndKeepsTheRest()
    {
        CredentialsAreAccepted();
        await SaveAsync(1, NewTestEnvironmentModel());

        ShouldGoTo(await SaveAsync(2, new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["EUR", "CZK"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR"
        }), 3);
        ShouldGoTo(await SaveAsync(3, new ConfigurationModel { LogoId = (int)GoPayLogo.None, PaymentMethodLogos = [GoPayPaymentMethodLogo.GOOGLE_PAY, GoPayPaymentMethodLogo.VISA] }), 4);
        ShouldGoTo(await SaveAsync(4, new ConfigurationModel { AlertEmailEnabled = true, AlertEmailAddress = "alerts@example.com" }), 5);

        var settings = await GetSettingsAsync();
        settings.TestGoId.Should().Be(GO_ID);
        settings.TestClientSecret.Should().Be(CLIENT_SECRET, "a later step posts no Client Secret and keeps the stored one");
        settings.AcceptedCurrencyCodes.Should().Equal("CZK", "EUR");
        settings.UnacceptedCurrencyBehavior.Should().Be(UnacceptedCurrencyBehavior.ChargeFallbackCurrency);
        settings.FallbackCurrencyCode.Should().Be("EUR");
        settings.Logo.Should().Be(GoPayLogo.None);
        settings.PaymentMethodLogos.Should().Equal(GoPayPaymentMethodLogo.VISA, GoPayPaymentMethodLogo.GOOGLE_PAY);
        settings.AlertEmailEnabled.Should().BeTrue();
        settings.AlertEmailAddress.Should().Be("alerts@example.com");
    }

    [Test]
    public async Task RulesOfTheConfigurationPageApplyToAStep()
    {
        var result = await SaveAsync(2, new ConfigurationModel
        {
            AcceptedCurrencyCodes = ["CZK"],
            UnacceptedCurrencyBehaviorId = (int)UnacceptedCurrencyBehavior.ChargeFallbackCurrency,
            FallbackCurrencyCode = "EUR"
        });

        result.Should().BeOfType<ViewResult>().Which.ViewData.ModelState.Keys.Should().Contain("Configuration.FallbackCurrencyCode");
        (await GetSettingsAsync()).AcceptedCurrencyCodes.Should().BeEmpty();
    }

    [Test]
    public async Task RepeatedSetupStartsFromTheCurrentValuesAndChangesNothingUntilAStepIsSaved()
    {
        await SaveSettingsAsync(new GoPaySettings
        {
            TestGoId = GO_ID,
            TestClientId = CLIENT_ID,
            TestClientSecret = CLIENT_SECRET,
            AcceptedCurrencyCodes = ["CZK"],
            Logo = GoPayLogo.GoPay,
            PaymentMethodLogos = [GoPayPaymentMethodLogo.APPLE_PAY],
            AlertEmailAddress = "alerts@example.com",
            AdditionalFee = 2M,
            DebugLog = true
        });
        var before = Newtonsoft.Json.JsonConvert.SerializeObject(await GetSettingsAsync());

        var first = await OpenAsync(1);
        first.Configuration.TestGoId.Should().Be(GO_ID);
        first.Configuration.TestClientSecretStored.Should().BeTrue();
        first.Configuration.TestClientSecret.Should().BeNull();
        (await OpenAsync(2)).Configuration.AcceptedCurrencyCodes.Should().Equal("CZK");
        (await OpenAsync(3)).Configuration.LogoId.Should().Be((int)GoPayLogo.GoPay);
        (await OpenAsync(3)).Configuration.PaymentMethodLogos.Should().Equal(GoPayPaymentMethodLogo.APPLE_PAY);
        (await OpenAsync(4)).Configuration.AlertEmailAddress.Should().Be("alerts@example.com");
        await OpenAsync(5);

        Newtonsoft.Json.JsonConvert.SerializeObject(await GetSettingsAsync()).Should().Be(before, "walking through the steps saves nothing");

        //saving one step keeps what the quick setup does not show
        await SaveAsync(3, new ConfigurationModel { LogoId = (int)GoPayLogo.Neutral });
        var settings = await GetSettingsAsync();
        settings.Logo.Should().Be(GoPayLogo.Neutral);
        settings.PaymentMethodLogos.Should().BeEmpty("the step posted no logo");
        settings.AdditionalFee.Should().Be(2M);
        settings.DebugLog.Should().BeTrue();
    }

    [Test]
    public async Task NoOverrideCheckboxesAreShownForASelectedStore()
    {
        SelectStoreScope(1);

        (await OpenAsync(1)).Configuration.ActiveStoreScopeConfiguration.Should().Be(0, "a saved step overrides all of its values");
    }

    [Test]
    public async Task FifthStepGivesTheWebhookAddressAndTheEventTypesToSendToGoPay()
    {
        var model = await OpenAsync(5);

        model.Configuration.WebhookUrls.Should().NotBeEmpty().And.OnlyContain(url => url.EndsWith("/Plugins/GoPay/Webhook"));
        model.Configuration.WebhookEventTypes.Should().Equal("payments.paid", "payments.canceled", "payments.timeouted", "refunds.succeeded", "refunds.failed");
    }

    [Test]
    public void QuickSetupHasNoSettingOfItsOwnAndItsViewShowsOnlyFieldsOfTheConfiguration()
    {
        typeof(QuickSetupModel).GetProperties().Select(property => property.Name).Should().BeEquivalentTo(
            "Step", "StepCount", "Configuration", "Checklist", "CustomProperties");

        var view = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "QuickSetup.cshtml"));
        var configureView = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "Configure.cshtml"));
        foreach (var fields in new[] { "_ConnectionFields", "_CheckoutFields", "_CurrenciesFields", "_AlertsFields", "_Webhooks" })
        {
            view.Should().Contain($@"<partial name=""~/Plugins/Payments.GoPay/Views/Admin/{fields}.cshtml"" for=""Configuration"" />");
            configureView.Should().Contain($@"<partial name=""~/Plugins/Payments.GoPay/Views/Admin/{fields}.cshtml"" />", "both pages show the same fields");
        }
        System.Text.RegularExpressions.Regex.Matches(view, @"<(nop-editor|nop-select|nop-textarea|input|select|textarea)\b[^>]*>").Select(match => match.Value)
            .Should().Equal([@"<input type=""hidden"" asp-for=""Step"" />"], "the quick setup has no field of its own");
        view.Should().Contain("Step5.Methods").And.Contain("Step5.ApplePay").And.Contain("Step5.Webhooks").And.Contain("_Checklist.cshtml");
        view.Should().Contain("@if (Model.Configuration.TestEnvironmentActive)").And.Contain("GoPayDefaults.TestCards").And.Contain("GoPayDefaults.TestPaymentsHelpUrl");
    }

    [Test]
    public async Task ConfigurationPageLeadsToTheQuickSetup()
    {
        ((ConfigurationModel)(await GetAsync()).Model).IsConfigured.Should().BeFalse();
        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = CLIENT_ID, TestClientSecret = CLIENT_SECRET });
        ((ConfigurationModel)(await GetAsync()).Model).IsConfigured.Should().BeTrue();

        var view = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "Configure.cshtml"));
        view.Should().Contain("gopay-quick-setup-start").And.Contain("gopay-quick-setup-repeat").And.Contain("!Model.IsConfigured");
        view.IndexOf("gopay-quick-setup-start", StringComparison.Ordinal).Should().BeLessThan(view.IndexOf("Configuration.Status", StringComparison.Ordinal));
    }
}

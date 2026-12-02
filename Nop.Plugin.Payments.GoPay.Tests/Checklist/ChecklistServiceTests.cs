using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Checklist;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.ScheduleTasks;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Checklist;

/// <summary>
/// The checklist as a whole (CHL-1, CHL-2, CHL-4): evaluated on the real shop of the tests, shown on the configuration page,
/// contacting GoPay only when the page opens
/// </summary>
[TestFixture]
public class ChecklistServiceTests : GoPayTest
{
    private const string GO_ID = "8123456789";

    private Mock<GoPayHttpClient> _client;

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
        _client = Context.Mock<GoPayHttpClient>();
        _client.Setup(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()))
            .ReturnsAsync(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = GoPayDefaults.Scopes });

        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(context => context.GetActiveStoreScopeConfigurationAsync()).ReturnsAsync(0);
        Context.Use(storeContext.Object);
    }

    private static string Text(string name, params object[] arguments)
    {
        return string.Format(Texts[$"Plugins.Payments.GoPay.Checklist.{name}"], arguments);
    }

    [Test]
    public void EveryItemIsRegisteredAndHasItsOwnPlace()
    {
        var items = Context.Get<IEnumerable<IGoPayChecklistItem>>().ToList();

        items.Should().HaveCountGreaterThanOrEqualTo(10);
        items.Select(item => item.Order).Should().OnlyHaveUniqueItems();

        //what the container gets is what the plugin has
        var registered = System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(Path.Combine(PluginSource.Directory, "Infrastructure", "NopStartup.cs")), @"AddScoped<IGoPayChecklistItem, (\w+)>")
            .Select(match => match.Groups[1].Value);
        registered.Should().BeEquivalentTo(items.Select(item => item.GetType().Name));
    }

    [Test]
    public async Task FreshInstallationShowsWhatHasToBeDone()
    {
        await SaveSettingsAsync(new GoPaySettings());

        var results = await Get<GoPayChecklistService>().EvaluateAsync(0, true);

        var problems = results.Where(result => result.Status == GoPayChecklistStatus.Problem).Select(result => result.Message).ToList();
        problems.Should().Contain(Text("Credentials.Missing", "Test environment"));
        problems.Should().Contain(Text("Method.Inactive"));
        problems.Should().Contain(Text("Currency.NoneAccepted"));
        results.Should().NotContain(result => result.Message.StartsWith("One check could not be made"));
        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never, "there are no credentials to ask about");
    }

    [Test]
    public async Task GoPayIsContactedOnlyWhenTheCallerAllowsIt()
    {
        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = "client", TestClientSecret = "secret" });

        await Get<GoPayChecklistService>().EvaluateAsync(0, false);
        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never);

        var results = await Get<GoPayChecklistService>().EvaluateAsync(0, true);
        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Once);
        results.Select(result => result.Message).Should().Contain(Text("Credentials.Accepted", "Test environment", GO_ID));
    }

    [Test]
    public async Task ItemThatCannotBeEvaluatedBecomesAWarningAndTheOthersAreEvaluated()
    {
        await SaveSettingsAsync(new GoPaySettings());
        var scheduleTaskService = new Mock<IScheduleTaskService>();
        scheduleTaskService.Setup(service => service.GetTaskByTypeAsync(It.IsAny<string>())).ThrowsAsync(new InvalidOperationException("the database is away"));
        Context.Use(scheduleTaskService.Object);
        var logger = new Mock<ILogger>();
        Context.Use(logger.Object);

        var results = await Get<GoPayChecklistService>().EvaluateAsync(0, false);

        results.Where(result => result.Message == Text("ItemFailed", "the database is away")).Should().HaveCount(2, "two items read schedule tasks")
            .And.OnlyContain(result => result.Status == GoPayChecklistStatus.Warning);
        results.Select(result => result.Message).Should().Contain(Text("Method.Inactive")).And.Contain(Text("Currency.NoneAccepted"));
    }

    [Test]
    public async Task ChecklistWritesNoSettingOfNopCommerce()
    {
        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = "client", TestClientSecret = "secret", AcceptedCurrencyCodes = ["USD"] });
        var settingService = GetService<ISettingService>();
        var before = (await settingService.GetAllSettingsAsync()).Select(setting => $"{setting.Name}|{setting.StoreId}|{setting.Value}").OrderBy(text => text).ToList();

        await Get<GoPayChecklistService>().EvaluateAsync(0, true);

        var after = (await settingService.GetAllSettingsAsync()).Select(setting => $"{setting.Name}|{setting.StoreId}|{setting.Value}").OrderBy(text => text).ToList();
        after.Should().Equal(before);
        (await settingService.LoadSettingAsync<PaymentSettings>()).ActivePaymentMethodSystemNames.Should().NotContain(GoPayDefaults.SystemName,
            "the plugin does not activate itself");
    }

    [Test]
    public async Task ConfigurationPageShowsTheChecklistEvaluatedWhenItOpens()
    {
        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = "client", TestClientSecret = "secret", AcceptedCurrencyCodes = ["USD"] });

        var model = (ConfigurationModel)((ViewResult)await Context.Create<GoPayController>().Configure()).Model;

        model.Checklist.Should().NotBeNull();
        model.Checklist.AllOk.Should().BeFalse("the payment option is not active in the shop of the tests");
        model.Checklist.TestEnvironmentActive.Should().BeTrue();
        model.Checklist.Items.Should().Contain(item => item.Status == GoPayChecklistStatus.Problem && item.Message == Text("Method.Inactive") &&
            item.Url == GoPayDefaults.AdminPath.PaymentMethods);
        model.Checklist.Items.Should().Contain(item => item.Status == GoPayChecklistStatus.Ok && item.Message == Text("Credentials.Accepted", "Test environment", GO_ID));
        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Once);
    }

    [Test]
    public void AllOkIsSaidOnlyWhenEveryItemIsOk()
    {
        new ChecklistModel
        {
            Items = [new() { Status = GoPayChecklistStatus.Ok }, new() { Status = GoPayChecklistStatus.Ok }]
        }.AllOk.Should().BeTrue();
        new ChecklistModel
        {
            Items = [new() { Status = GoPayChecklistStatus.Ok }, new() { Status = GoPayChecklistStatus.Warning }]
        }.AllOk.Should().BeFalse();
    }

    [Test]
    public void ViewSaysAllOkInOneLineAndOffersCheckAgain()
    {
        var view = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "_Checklist.cshtml"));

        view.Should().Contain("Model.AllOk").And.Contain("Plugins.Payments.GoPay.Checklist.AllOk");
        view.Should().Contain("Plugins.Payments.GoPay.Checklist.CheckAgain").And.Contain("GoPayDefaults.Route.Configuration");
        view.Should().Contain("item.Url");
        File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "Configure.cshtml")).Should().Contain("_Checklist.cshtml");
    }
}

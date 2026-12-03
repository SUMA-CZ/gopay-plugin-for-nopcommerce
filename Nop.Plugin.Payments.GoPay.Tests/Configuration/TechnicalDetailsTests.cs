using System.Text.RegularExpressions;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Localization;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Localization;
using Nop.Services.Messages;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// The "Technical details" page (TEC-1 to TEC-3): what it shows is what is stored, its two buttons do what they say,
/// and neither the page nor "Copy everything as text" carries a secret
/// </summary>
[TestFixture]
public class TechnicalDetailsTests : GoPayTest
{
    private const string GO_ID = "8123456789";
    private const string CLIENT_SECRET = "cs_a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6";
    private const string ACCESS_TOKEN = "eyJhbGciOiJSUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl";
    private const string PAYMENT_SECRET = "ps_4d2f9a51b7e30c68a1c5e9f03b7d2e46";

    private List<(string Type, string Message)> _notifications;
    private Mock<GoPayHttpClient> _client;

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
    public async Task SetUpAsync()
    {
        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(context => context.GetActiveStoreScopeConfigurationAsync()).ReturnsAsync(0);
        Context.Use(storeContext.Object);

        _notifications = new List<(string, string)>();
        var notificationService = new Mock<INotificationService>();
        notificationService.Setup(service => service.SuccessNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => _notifications.Add(("success", message)));
        notificationService.Setup(service => service.WarningNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => _notifications.Add(("warning", message)));
        notificationService.Setup(service => service.ErrorNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => _notifications.Add(("error", message)));
        Context.Use(notificationService.Object);

        _client = Context.Mock<GoPayHttpClient>();
        _client.Setup(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()))
            .ReturnsAsync(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = GoPayDefaults.Scopes });

        await SaveSettingsAsync(new GoPaySettings { TestGoId = GO_ID, TestClientId = "1234567890", TestClientSecret = CLIENT_SECRET });
    }

    private async Task<TechnicalDetailsModel> OpenAsync()
    {
        var result = (ViewResult)await Context.Create<GoPayController>().TechnicalDetails();
        result.ViewName.Should().Be("~/Plugins/Payments.GoPay/Views/Admin/TechnicalDetails.cshtml");

        return (TechnicalDetailsModel)result.Model;
    }

    [Test]
    public async Task PageShowsVersionsTheConfiguredEnvironmentAndTheAddressesGivenToGoPay()
    {
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, "payment:read payment:write");
        await Get<GoPayAccountStateService>().UpdateAsync(false, GO_ID, state =>
        {
            state.TokenObtainedOnUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
            state.TokenExpiresOnUtc = new DateTime(2026, 12, 1, 10, 15, 0, DateTimeKind.Utc);
            state.EventLogCursorUtc = new DateTime(2026, 12, 1, 9, 58, 0, DateTimeKind.Utc);
            state.EventsProcessed = 7;
            state.LastNotificationOnUtc = new DateTime(2026, 12, 1, 9, 59, 0, DateTimeKind.Utc);
            state.LastRefusedWebhookOnUtc = new DateTime(2026, 12, 1, 9, 30, 0, DateTimeKind.Utc);
            state.LastRefusedWebhookReason = "the signature does not match";
        });

        var model = await OpenAsync();

        model.PluginVersion.Should().Be(GoPayDefaults.PluginVersion);
        model.DocumentationRelease.Should().Be("5.2.0");
        model.NopVersion.Should().Be(NopVersion.FULL_VERSION);

        var environment = model.Environments.Should().ContainSingle("only the test environment is configured").Subject;
        environment.IsProduction.Should().BeFalse();
        environment.IsActive.Should().BeTrue();
        environment.ApiUrl.Should().Be("https://gw.sandbox.gopay.com/gp-gw/api/4.0/");
        environment.GoId.Should().Be(GO_ID);
        environment.ClientId.Should().Be("1234567890");
        environment.ClientSecretStored.Should().BeTrue();
        var values = environment.Values.ToDictionary(value => value.Name, value => value.Value);
        values["Credentials accepted"].Should().Be("yes");
        values["Permissions granted"].Should().Be("payment:read payment:write");
        values["Access obtained"].Should().Be("2026-12-01 10:00:00 UTC");
        values["Access runs out"].Should().Be("2026-12-01 10:15:00 UTC");
        values["Last event read (cursor)"].Should().Be("2026-12-01 09:58:00 UTC");
        values["Events processed"].Should().Be("7");
        values["Last notification"].Should().Be("2026-12-01 09:59:00 UTC");
        values["Last webhook"].Should().Be("-");
        values["Last refused webhook"].Should().Be("2026-12-01 09:30:00 UTC: the signature does not match");

        var addresses = model.Addresses.First();
        addresses.ReturnUrl.Should().EndWith("/Plugins/GoPay/Return");
        addresses.NotificationUrl.Should().EndWith("/Plugins/GoPay/Notification");
        addresses.WebhookUrl.Should().EndWith("/Plugins/GoPay/Webhook");
        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never, "opening the page asks GoPay nothing");
    }

    [Test]
    public async Task ExchangesAreListedNewestFirstAndNoSecretIsOnThePageOrInTheCopiedText()
    {
        var exchanges = GetService<IRepository<GoPayExchange>>();
        await exchanges.InsertAsync(new GoPayExchange
        {
            CreatedOnUtc = DateTime.UtcNow.AddMinutes(-2),
            Direction = GoPayExchangeDirection.Request,
            GoId = GO_ID,
            Method = "POST",
            Path = "/oauth2/token",
            StatusCode = 200,
            DurationMilliseconds = 120,

            //what a faulty recorder could have let through; the page removes it again
            RequestContent = $"POST /oauth2/token\nAuthorization: Basic abc\n\nclient_secret={CLIENT_SECRET}",
            ResponseContent = $"{{\"access_token\":\"{ACCESS_TOKEN}\",\"payment_secret\":\"{PAYMENT_SECRET}\"}}"
        });
        await exchanges.InsertAsync(new GoPayExchange
        {
            CreatedOnUtc = DateTime.UtcNow.AddMinutes(-1),
            Direction = GoPayExchangeDirection.Request,
            GoId = GO_ID,
            Method = "GET",
            Path = "/payments/300000001",
            StatusCode = 404,
            DurationMilliseconds = 80,
            Error = "{\"code\":404,\"error\":\"NOT_FOUND\",\"message\":\"Payment not found\"}"
        });

        var model = await OpenAsync();

        model.Exchanges.Select(exchange => exchange.Request).Should().Equal("GET /payments/300000001", "POST /oauth2/token");
        model.Exchanges[0].StatusCode.Should().Be(404);
        model.Exchanges[0].Error.Should().Contain("Payment not found", "GoPay's error answer is shown in full");
        model.Exchanges[1].RequestContent.Should().NotBeNullOrEmpty();
        model.Text.Should().Contain("GET /payments/300000001 | 404 | 80 ms").And.Contain($"GoID: {GO_ID}").And.Contain("Client Secret stored: yes");

        var everything = Newtonsoft.Json.JsonConvert.SerializeObject(model);
        everything.Should().NotContain(CLIENT_SECRET).And.NotContain(ACCESS_TOKEN).And.NotContain(PAYMENT_SECRET);
    }

    [Test]
    public async Task PageIsInTheLanguageOfTheAdminAndTheCopiedTextIsEnglish()
    {
        var languageService = GetService<ILanguageService>();
        var czech = new Language { Name = "Čeština", LanguageCulture = "cs-CZ", UniqueSeoCode = "cs", Published = true, DisplayOrder = 2 };
        await languageService.InsertLanguageAsync(czech);
        await Get<GoPayLocaleService>().InstallAsync();
        try
        {
            var workContext = new Mock<IWorkContext>();
            workContext.Setup(context => context.GetWorkingLanguageAsync()).ReturnsAsync(czech);
            Context.Use(workContext.Object);
            await GetService<IRepository<GoPayExchange>>().InsertAsync(new GoPayExchange
            {
                CreatedOnUtc = DateTime.UtcNow,
                Direction = GoPayExchangeDirection.Notification,
                GoId = GO_ID,
                Method = "GET",
                Path = "/Plugins/GoPay/Notification"
            });

            var model = await OpenAsync();

            model.Environments.Should().ContainSingle().Which.Values.Should().Contain(("Přihlašovací údaje přijaty", "neověřeno"));
            model.Exchanges.Should().ContainSingle().Which.Direction.Should().Be("Notifikace");
            model.Exchanges[0].Environment.Should().Be($"testovací {GO_ID}");
            model.Text.Should().Contain("Credentials accepted: not checked").And.Contain($"| Notification | test {GO_ID} |");
        }
        finally
        {
            await languageService.DeleteLanguageAsync(czech);
        }
    }

    [Test]
    public async Task OnlyTheLastExchangesAreShown()
    {
        var exchanges = GetService<IRepository<GoPayExchange>>();
        for (var i = 0; i < GoPayDefaults.TechnicalDetailsExchanges + 5; i++)
            await exchanges.InsertAsync(new GoPayExchange { CreatedOnUtc = DateTime.UtcNow, Direction = GoPayExchangeDirection.Request, Method = "GET", Path = $"/payments/{i}" });

        var model = await OpenAsync();

        model.Exchanges.Should().HaveCount(GoPayDefaults.TechnicalDetailsExchanges);
        model.Exchanges[0].Request.Should().Be($"GET /payments/{GoPayDefaults.TechnicalDetailsExchanges + 4}");
    }

    [Test]
    public async Task TestTheConnectionChecksTheCredentialsWithGoPayAndRecordsTheOutcome()
    {
        var result = await Context.Create<GoPayController>().TestConnection();

        result.Should().BeOfType<RedirectToActionResult>().Which.ActionName.Should().Be("TechnicalDetails");
        _client.Verify(client => client.CheckCredentialsAsync(It.Is<GoPayCredentials>(credentials => credentials.GoId == GO_ID && !credentials.IsProduction)), Times.Once);
        _notifications.Should().ContainSingle().Which.Type.Should().Be("success");
        (await Get<GoPayAccountStateService>().AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();

        _client.Setup(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()))
            .ReturnsAsync(new GoPayCredentialsCheckResult { Error = new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Wrong credentials") });
        _notifications.Clear();
        await Context.Create<GoPayController>().TestConnection();

        _notifications.Should().ContainSingle().Which.Type.Should().Be("error");
        (await Get<GoPayAccountStateService>().AreCredentialsRejectedAsync(false, GO_ID)).Should().BeTrue();
    }

    [Test]
    public async Task TestTheConnectionWithoutCredentialsSaysThereIsNothingToTest()
    {
        await SaveSettingsAsync(new GoPaySettings());

        await Context.Create<GoPayController>().TestConnection();

        _client.Verify(client => client.CheckCredentialsAsync(It.IsAny<GoPayCredentials>()), Times.Never);
        _notifications.Should().ContainSingle().Which.Type.Should().Be("warning");
        (await OpenAsync()).Environments.Should().BeEmpty();
    }

    [Test]
    public async Task ReadTheEventLogNowRunsTheReadAndTellsHowItEnded()
    {
        var eventService = Context.Mock<GoPayEventService>();
        eventService.Setup(service => service.ReadEventLogAsync()).Returns(Task.CompletedTask);

        var result = await Context.Create<GoPayController>().ReadEventLog();

        result.Should().BeOfType<RedirectToActionResult>().Which.ActionName.Should().Be("TechnicalDetails");
        eventService.Verify(service => service.ReadEventLogAsync(), Times.Once);
        _notifications.Should().ContainSingle().Which.Type.Should().Be("success");

        eventService.Setup(service => service.ReadEventLogAsync()).ThrowsAsync(new NopException("The event log of test GoID 8123456789 could not be read."));
        _notifications.Clear();
        await Context.Create<GoPayController>().ReadEventLog();

        _notifications.Should().Equal(("error", "The event log of test GoID 8123456789 could not be read."));
    }

    [Test]
    public void ViewHasTheThreeButtonsAndIsReachedFromTheAdvancedPart()
    {
        var view = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "TechnicalDetails.cshtml"));

        view.Should().Contain("name=\"test-connection\"").And.Contain("name=\"read-event-log\"").And.Contain("id=\"gopay-copy-details\"");
        view.Should().Contain("@Model.Text");
        File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "Configure.cshtml")).Should().Contain("GoPayDefaults.Route.TechnicalDetails");
    }

    [Test]
    public void WideTablesScrollInsideTheirCardAndLongValuesWrap()
    {
        var view = File.ReadAllText(Path.Combine(PluginSource.Directory, "Views", "Admin", "TechnicalDetails.cshtml"));

        //the addresses and the exchanges are wider than the page of a common screen
        Regex.Matches(view, "table-responsive").Should().HaveCount(2);
        view.Should().Contain(@"<table class=""table table-sm text-break"">");
        view.Should().Contain(@"<td class=""text-break"">@exchange.Request</td>").And.Contain(@"<td class=""text-break"">@exchange.Error</td>");
        Regex.Matches(view, @"<pre style=""white-space: pre-wrap;"">").Should().HaveCount(2);
    }
}

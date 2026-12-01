using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Plugin.Payments.GoPay.Validators;
using Nop.Services.Messages;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Configuration;

/// <summary>
/// Base class of the tests of the configuration page. GoPay (the credentials check of the client), the account state,
/// the notifications shown to the merchant and the store scope selected in admin are replaced; the settings are stored for real.
/// The texts of the plugin are installed, so that the messages can be read
/// </summary>
public abstract class ConfigurationTest : GoPayTest
{
    protected const string GO_ID = "8123456789";
    protected const string CLIENT_ID = "1234567890";
    protected const string CLIENT_SECRET = "cs_a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6";
    protected const string PRODUCTION_GO_ID = "8987654321";
    protected const string PRODUCTION_CLIENT_ID = "1987654321";
    protected const string PRODUCTION_CLIENT_SECRET = "cs_z9Y8x7W6v5U4t3S2r1Q0p9O8n7M6l5K4";
    protected const string SUCCESS = "success";
    protected const string WARNING = "warning";
    protected const string ERROR = "error";

    private int _storeScope;

    /// <summary>
    /// Gets the client whose credentials check is set up by the tests; it accepts everything unless told otherwise
    /// </summary>
    protected Mock<GoPayHttpClient> Client { get; private set; }

    /// <summary>
    /// Gets the account state service the outcome of the credentials check is written to
    /// </summary>
    protected Mock<GoPayAccountStateService> AccountStateService { get; private set; }

    /// <summary>
    /// Gets the notifications shown to the merchant, in the order they were raised
    /// </summary>
    protected List<(string Type, string Message)> Notifications { get; private set; }

    /// <summary>
    /// Gets the credentials the client was asked to check
    /// </summary>
    protected List<GoPayCredentials> CheckedCredentials { get; private set; }

    /// <summary>
    /// Gets the English texts of the plugin
    /// </summary>
    protected static IDictionary<string, string> Texts => GoPayLocaleService.LoadResources("en");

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
    public void SetUpConfiguration()
    {
        _storeScope = 0;
        var storeContext = new Mock<IStoreContext>();
        storeContext.Setup(context => context.GetActiveStoreScopeConfigurationAsync()).ReturnsAsync(() => _storeScope);
        Context.Use(storeContext.Object);

        Notifications = new List<(string Type, string Message)>();
        var notificationService = new Mock<INotificationService>();
        notificationService.Setup(service => service.SuccessNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => Notifications.Add((SUCCESS, message)));
        notificationService.Setup(service => service.WarningNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => Notifications.Add((WARNING, message)));
        notificationService.Setup(service => service.ErrorNotification(It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<int>()))
            .Callback((string message, bool _, int _) => Notifications.Add((ERROR, message)));
        Context.Use(notificationService.Object);

        CheckedCredentials = new List<GoPayCredentials>();
        Client = Context.Mock<GoPayHttpClient>();
        GoPayAnswers(new GoPayCredentialsCheckResult { Accepted = true, GrantedScopes = GoPayDefaults.Scopes });

        AccountStateService = Context.Mock<GoPayAccountStateService>();
    }

    /// <summary>
    /// Select the store scope of the admin area: 0 for all stores, otherwise a store
    /// </summary>
    protected void SelectStoreScope(int storeId)
    {
        _storeScope = storeId;
    }

    /// <summary>
    /// Set the result of the credentials check of one environment, or of both
    /// </summary>
    protected void GoPayAnswers(GoPayCredentialsCheckResult result, bool? isProduction = null)
    {
        Client.Setup(client => client.CheckCredentialsAsync(It.Is<GoPayCredentials>(credentials => isProduction == null || credentials.IsProduction == isProduction)))
            .Callback((GoPayCredentials credentials) => CheckedCredentials.Add(credentials))
            .ReturnsAsync(result);
    }

    /// <summary>
    /// Set the credentials check to fail the way the client reports a failure
    /// </summary>
    protected void GoPayRejects(int? statusCode, string error = null, string message = null, bool? isProduction = null)
    {
        GoPayAnswers(new GoPayCredentialsCheckResult
        {
            Error = new GoPayApiException(statusCode is null ? "No answer from GoPay within 10 s" : "GoPay refused the request", statusCode, error, message)
        }, isProduction);
    }

    /// <summary>
    /// Get what the page posts when the merchant filled in the test environment and nothing else
    /// </summary>
    protected static ConfigurationModel NewTestEnvironmentModel(string clientSecret = CLIENT_SECRET)
    {
        return new ConfigurationModel { TestGoId = GO_ID, TestClientId = CLIENT_ID, TestClientSecret = clientSecret };
    }

    /// <summary>
    /// Open the configuration page
    /// </summary>
    protected async Task<ViewResult> GetAsync()
    {
        return (ViewResult)await Context.Create<GoPayController>().Configure();
    }

    /// <summary>
    /// Post the configuration page the way the shop does: the model is validated first (AutoValidation filter of nopCommerce),
    /// the failures go to the model state, then the action runs
    /// </summary>
    protected async Task<IActionResult> PostAsync(ConfigurationModel model)
    {
        var controller = Context.Create<GoPayController>();

        //the model binder records what was posted
        controller.ModelState.SetModelValue(nameof(ConfigurationModel.TestClientSecret), model.TestClientSecret, model.TestClientSecret);
        controller.ModelState.SetModelValue(nameof(ConfigurationModel.ProductionClientSecret), model.ProductionClientSecret, model.ProductionClientSecret);
        controller.ModelState.MarkFieldValid(nameof(ConfigurationModel.TestClientSecret));
        controller.ModelState.MarkFieldValid(nameof(ConfigurationModel.ProductionClientSecret));

        var validationResult = await Context.Create<ConfigurationValidator>().ValidateAsync(model);
        foreach (var failure in validationResult.Errors)
            controller.ModelState.AddModelError(failure.PropertyName, failure.ErrorMessage);

        return await controller.Configure(model);
    }

    /// <summary>
    /// Get the stored settings: shared by all stores, or of a store
    /// </summary>
    protected async Task<GoPaySettings> GetSettingsAsync(int storeId = 0)
    {
        return await Get<GoPaySettingsProvider>().GetSettingsAsync(storeId);
    }
}

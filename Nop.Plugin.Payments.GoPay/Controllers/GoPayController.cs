using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Validators;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Security;
using Nop.Web.Framework;
using Nop.Web.Framework.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the admin controller of the plugin. Every action requires the permission to manage payment methods
/// </summary>
[AuthorizeAdmin]
[Area(AreaNames.ADMIN)]
[AutoValidateAntiforgeryToken]
public class GoPayController : BasePaymentController
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAdminModelFactory _modelFactory;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayEventService _eventService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly ILocalizationService _localizationService;
    private readonly INotificationService _notificationService;
    private readonly ISettingService _settingService;
    private readonly IStoreContext _storeContext;

    #endregion

    #region Ctor

    public GoPayController(GoPayAccountStateService accountStateService,
        GoPayAdminModelFactory modelFactory,
        GoPayAlertService alertService,
        GoPayEventService eventService,
        GoPayHttpClient goPayHttpClient,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        ILocalizationService localizationService,
        INotificationService notificationService,
        ISettingService settingService,
        IStoreContext storeContext)
    {
        _accountStateService = accountStateService;
        _modelFactory = modelFactory;
        _alertService = alertService;
        _eventService = eventService;
        _goPayHttpClient = goPayHttpClient;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _localizationService = localizationService;
        _notificationService = notificationService;
        _settingService = settingService;
        _storeContext = storeContext;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Check the saved credentials of one environment with GoPay, record the outcome for the account and tell the merchant.
    /// Nothing happens when the credentials of the environment are not filled in
    /// </summary>
    /// <param name="previousSettings">Settings before they were saved</param>
    /// <param name="settings">Saved settings</param>
    /// <param name="storeScope">Store scope the settings belong to; 0 for all stores</param>
    /// <param name="isProduction">Whether to check the credentials of the production environment; otherwise of the test environment</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task CheckCredentialsAsync(GoPaySettings previousSettings, GoPaySettings settings, int storeScope, bool isProduction)
    {
        var credentials = _settingsProvider.GetCredentials(settings, isProduction);
        if (credentials is null)
            return;

        var environment = await _localizationService.GetResourceAsync(isProduction
            ? "Plugins.Payments.GoPay.Configuration.Connection.Production"
            : "Plugins.Payments.GoPay.Configuration.Connection.Test");

        var result = await _goPayHttpClient.CheckCredentialsAsync(credentials);
        if (result?.Accepted ?? false)
        {
            await _accountStateService.SetCredentialsAcceptedAsync(isProduction, credentials.GoId, result.GrantedScopes);
            _notificationService.SuccessNotification(string.Format(
                await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Configuration.Credentials.Accepted"), environment));

            if (result.MissingScopes?.Any() ?? false)
            {
                _notificationService.WarningNotification(string.Format(
                    await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Configuration.Credentials.MissingScopes"),
                    environment, string.Join(", ", result.MissingScopes)));
            }

            return;
        }

        //GoPay's own words follow the plain sentence
        var error = result?.Error;
        var goPayDetails = error?.GoPayDetails ?? string.Empty;

        var previousCredentials = _settingsProvider.GetCredentials(previousSettings, isProduction);
        var unchanged = previousCredentials is not null &&
            previousCredentials.GoId == credentials.GoId &&
            previousCredentials.ClientId == credentials.ClientId &&
            previousCredentials.ClientSecret == credentials.ClientSecret;
        var refused = result?.Refused ?? false;

        //no verdict of GoPay on credentials that did not change: what GoPay said about them last time stays, acceptance or rejection
        if (!refused && unchanged && await _accountStateService.AreCredentialsAcceptedAsync(isProduction, credentials.GoId))
        {
            _notificationService.WarningNotification(string.Format(
                await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Configuration.Credentials.NotChecked"), environment, goPayDetails));

            return;
        }

        //only a refusal of GoPay is a rejection. New credentials GoPay could not be asked about are not known to work:
        //the payment option is not offered with them, and they are checked again when this page is opened
        if (!refused)
        {
            if (!unchanged || !await _accountStateService.AreCredentialsRejectedAsync(isProduction, credentials.GoId))
                await _accountStateService.SetCredentialsNotCheckedAsync(isProduction, credentials.GoId, goPayDetails);

            _notificationService.WarningNotification(string.Format(await _localizationService.GetResourceAsync(error is { NoAnswer: true }
                ? "Plugins.Payments.GoPay.Configuration.Credentials.Unreachable"
                : "Plugins.Payments.GoPay.Configuration.Credentials.Failed"), environment, goPayDetails));

            return;
        }

        //credentials that worked until now and did not change: the merchant is alerted, as when any other call to GoPay learns it.
        //Newly entered ones are only told to whoever entered them
        var news = await _accountStateService.SetCredentialsRejectedAsync(isProduction, credentials.GoId, goPayDetails);
        if (news && unchanged)
        {
            await _alertService.RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
            {
                Key = credentials.AccountKey,
                StoreId = storeScope > 0 ? storeScope : null,
                GoPayDetails = goPayDetails
            });
        }

        //the client tells when GoPay accepted the Client ID and the Client Secret and refused them for the GoID
        var reason = result.GoIdRejected
            ? "Plugins.Payments.GoPay.Configuration.Credentials.GoIdNotUsable"
            : error.CredentialsRejected
                ? "Plugins.Payments.GoPay.Configuration.Credentials.WrongClient"
                : "Plugins.Payments.GoPay.Configuration.Credentials.Failed";
        _notificationService.ErrorNotification(string.Format(await _localizationService.GetResourceAsync(reason), environment, goPayDetails));
    }

    /// <summary>
    /// Save a configuration for the store scope selected in admin and check its credentials with GoPay.
    /// The configuration page and the quick setup both save through here
    /// </summary>
    /// <param name="model">Configuration model that passed the validation</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task SaveConfigurationAsync(ConfigurationModel model)
    {
        //load settings for a chosen store scope
        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var previousSettings = await _settingsProvider.GetSettingsAsync(storeScope);
        var settings = await _modelFactory.PrepareSettingsAsync(model);

        //save settings
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.UseProduction, model.UseProduction_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.TestGoId, model.TestGoId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.TestClientId, model.TestClientId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.TestClientSecret, model.TestClientSecret_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.ProductionGoId, model.ProductionGoId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.ProductionClientId, model.ProductionClientId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.ProductionClientSecret, model.ProductionClientSecret_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.Logo, model.LogoId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.PaymentMethodLogos, model.PaymentMethodLogos_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AcceptedCurrencyCodes, model.AcceptedCurrencyCodes_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.UnacceptedCurrencyBehavior, model.UnacceptedCurrencyBehaviorId_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.FallbackCurrencyCode, model.FallbackCurrencyCode_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AlertEmailEnabled, model.AlertEmailEnabled_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AlertEmailAddress, model.AlertEmailAddress_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AlertSmsEnabled, model.AlertSmsEnabled_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AlertSmsPhoneNumber, model.AlertSmsPhoneNumber_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AdditionalFee, model.AdditionalFee_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.AdditionalFeePercentage, model.AdditionalFeePercentage_OverrideForStore, storeScope, false);
        await _settingService.SaveSettingOverridablePerStoreAsync(settings, x => x.DebugLog, model.DebugLog_OverrideForStore, storeScope, false);

        //now clear settings cache
        await _settingService.ClearCacheAsync();

        _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Admin.Plugins.Saved"));

        //rejected credentials stay saved; the account is marked as not accepted
        settings = await _settingsProvider.GetSettingsAsync(storeScope);
        await CheckCredentialsAsync(previousSettings, settings, storeScope, false);
        await CheckCredentialsAsync(previousSettings, settings, storeScope, true);
    }

    #endregion

    #region Methods

    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure()
    {
        var model = await _modelFactory.PrepareConfigurationModelAsync();

        return View("~/Plugins/Payments.GoPay/Views/Admin/Configure.cshtml", model);
    }

    [HttpPost, ActionName("Configure")]
    [FormValueRequired("save")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> Configure(ConfigurationModel model)
    {
        if (!ModelState.IsValid)
        {
            //a Client Secret that was typed is not sent back, not even with the form it came in
            foreach (var name in new[] { nameof(ConfigurationModel.TestClientSecret), nameof(ConfigurationModel.ProductionClientSecret) })
            {
                if (ModelState.TryGetValue(name, out var entry))
                {
                    entry.RawValue = null;
                    entry.AttemptedValue = null;
                }
            }

            return View("~/Plugins/Payments.GoPay/Views/Admin/Configure.cshtml", await _modelFactory.PrepareConfigurationModelAsync(model));
        }

        await SaveConfigurationAsync(model);

        return RedirectToAction("Configure");
    }

    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> QuickSetup(int step = 1)
    {
        var model = await _modelFactory.PrepareQuickSetupModelAsync(step);

        return View("~/Plugins/Payments.GoPay/Views/Admin/QuickSetup.cshtml", model);
    }

    /// <summary>
    /// Save a step of the quick setup: its values are put into the stored configuration, which is then validated and saved
    /// the way the configuration page saves it. The next step follows; after the first step only when GoPay accepts
    /// the credentials of the environment in use
    /// </summary>
    /// <param name="model">Posted step</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the step again when it was not saved; otherwise a redirect to the step that follows
    /// </returns>
    [HttpPost, ActionName("QuickSetup")]
    [FormValueRequired("save")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> QuickSetupSave(QuickSetupModel model)
    {
        var step = Math.Clamp(model?.Step ?? 1, 1, GoPayDefaults.QuickSetupSteps);
        var configuration = await _modelFactory.MergeQuickSetupStepAsync(step, model?.Configuration ?? new ConfigurationModel());

        //the posted step is a part of the configuration; the rules are those of the whole
        ModelState.Clear();
        var validation = await new ConfigurationValidator(_modelFactory, _localizationService).ValidateAsync(configuration);
        foreach (var failure in validation.Errors)
            ModelState.AddModelError($"{nameof(QuickSetupModel.Configuration)}.{failure.PropertyName}", failure.ErrorMessage);

        if (!ModelState.IsValid)
        {
            return View("~/Plugins/Payments.GoPay/Views/Admin/QuickSetup.cshtml",
                await _modelFactory.PrepareQuickSetupModelAsync(step, await _modelFactory.PrepareConfigurationModelAsync(configuration)));
        }

        await SaveConfigurationAsync(configuration);

        //the credentials are checked before the next step
        if (step == 1)
        {
            var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
            var credentials = _settingsProvider.GetActiveCredentials(await _settingsProvider.GetSettingsAsync(storeScope));
            if (credentials is null || !await _accountStateService.AreCredentialsAcceptedAsync(credentials.IsProduction, credentials.GoId))
            {
                if (credentials is null)
                    _notificationService.WarningNotification(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.QuickSetup.Credentials.Missing"));

                return RedirectToAction("QuickSetup", new { step });
            }
        }

        return RedirectToAction("QuickSetup", new { step = Math.Min(step + 1, GoPayDefaults.QuickSetupSteps) });
    }

    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> TechnicalDetails()
    {
        return View("~/Plugins/Payments.GoPay/Views/Admin/TechnicalDetails.cshtml", await _modelFactory.PrepareTechnicalDetailsModelAsync());
    }

    /// <summary>
    /// Check the saved credentials of both environments with GoPay now and tell the outcome, as saving the configuration does
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains a redirect to the page
    /// </returns>
    [HttpPost, ActionName("TechnicalDetails")]
    [FormValueRequired("test-connection")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> TestConnection()
    {
        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingsProvider.GetSettingsAsync(storeScope);
        if (_settingsProvider.GetCredentials(settings, false) is null && _settingsProvider.GetCredentials(settings, true) is null)
            _notificationService.WarningNotification(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.TechnicalDetails.NothingToTest"));

        await CheckCredentialsAsync(settings, settings, storeScope, false);
        await CheckCredentialsAsync(settings, settings, storeScope, true);

        return RedirectToAction("TechnicalDetails");
    }

    /// <summary>
    /// Read GoPay's event log now, as the schedule task does, and tell how it ended
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains a redirect to the page
    /// </returns>
    [HttpPost, ActionName("TechnicalDetails")]
    [FormValueRequired("read-event-log")]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> ReadEventLog()
    {
        try
        {
            await _eventService.ReadEventLogAsync();
            _notificationService.SuccessNotification(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.TechnicalDetails.EventLogRead"));
        }
        catch (Exception exception)
        {
            _notificationService.ErrorNotification(exception.Message);
        }

        return RedirectToAction("TechnicalDetails");
    }

    /// <summary>
    /// Check the payments of an order with GoPay now, for the button of the GoPay block of the admin order page.
    /// A payment that ended unpaid (cancelled, expired) is not asked about. What GoPay refused or could not answer
    /// is told to the admin as a message; nothing ends with an error page
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the JSON result; the page shows the queued notifications when it is loaded again
    /// </returns>
    [HttpPost]
    [CheckPermission(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)]
    public async Task<IActionResult> CheckStatus(int orderId)
    {
        var payments = (await _paymentRecordService.GetByOrderIdAsync(orderId))
            .Where(payment => payment.State is not (GoPayDefaults.PaymentState.CANCELED or GoPayDefaults.PaymentState.TIMEOUTED))
            .ToList();
        if (!payments.Any())
        {
            _notificationService.WarningNotification(await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.OrderBlock.CheckStatus.Nothing"));

            return Json(new { Result = true });
        }

        var changed = false;
        var checkedCount = 0;
        foreach (var payment in payments)
        {
            var result = await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.ADMIN);
            changed |= result.Changed;
            if (result.Outcome == GoPaySyncOutcome.Synchronized)
                checkedCount++;
            else if (!string.IsNullOrWhiteSpace(result.Message))
                _notificationService.WarningNotification(result.Message);
        }

        if (checkedCount > 0)
        {
            _notificationService.SuccessNotification(string.Format(await _localizationService.GetResourceAsync(changed
                ? "Plugins.Payments.GoPay.OrderBlock.CheckStatus.Changed"
                : "Plugins.Payments.GoPay.OrderBlock.CheckStatus.Unchanged"), checkedCount));
        }

        return Json(new { Result = true });
    }

    #endregion
}

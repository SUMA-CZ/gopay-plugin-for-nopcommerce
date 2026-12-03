using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc.Rendering;
using Newtonsoft.Json;
using Nop.Core;
using Nop.Core.Domain.ScheduleTasks;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Admin;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services;
using Nop.Services.Common;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Orders;
using Nop.Services.ScheduleTasks;
using Nop.Services.Security;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Factories;

/// <summary>
/// Represents the factory of the models of the admin pages
/// </summary>
public class GoPayAdminModelFactory
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayChecklistService _checklistService;
    private readonly GoPayCurrencyService _currencyService;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayRefundRecordService _refundRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPayWebhookKeyCache _webhookKeyCache;
    private readonly IDateTimeHelper _dateTimeHelper;
    private readonly IGenericAttributeService _genericAttributeService;
    private readonly IOrderService _orderService;
    private readonly IPermissionService _permissionService;
    private readonly IRepository<GoPayExchange> _exchangeRepository;
    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;
    private readonly IStoreContext _storeContext;
    private readonly IStoreService _storeService;
    private readonly IWorkContext _workContext;

    #endregion

    #region Ctor

    public GoPayAdminModelFactory(GoPayAccountStateService accountStateService,
        GoPayChecklistService checklistService,
        GoPayCurrencyService currencyService,
        GoPayLocaleService localeService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPayWebhookKeyCache webhookKeyCache,
        IDateTimeHelper dateTimeHelper,
        IGenericAttributeService genericAttributeService,
        IOrderService orderService,
        IPermissionService permissionService,
        IRepository<GoPayExchange> exchangeRepository,
        IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IStoreContext storeContext,
        IStoreService storeService,
        IWorkContext workContext)
    {
        _accountStateService = accountStateService;
        _checklistService = checklistService;
        _currencyService = currencyService;
        _localeService = localeService;
        _paymentRecordService = paymentRecordService;
        _refundRecordService = refundRecordService;
        _settingsProvider = settingsProvider;
        _webhookKeyCache = webhookKeyCache;
        _dateTimeHelper = dateTimeHelper;
        _genericAttributeService = genericAttributeService;
        _orderService = orderService;
        _permissionService = permissionService;
        _exchangeRepository = exchangeRepository;
        _scheduleTaskService = scheduleTaskService;
        _settingService = settingService;
        _storeContext = storeContext;
        _storeService = storeService;
        _workContext = workContext;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Prepare the configuration model from settings
    /// </summary>
    /// <param name="settings">Settings whose values the page shows</param>
    /// <param name="storedSettings">Settings as they are stored for the store scope</param>
    /// <param name="storeScope">Store scope selected in admin</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the configuration model; it carries no Client Secret
    /// </returns>
    private static async Task<ConfigurationModel> PrepareConfigurationModelAsync(GoPaySettings settings, GoPaySettings storedSettings, int storeScope)
    {
        var acceptedCurrencyCodes = GetSupportedCurrencyCodes(settings.AcceptedCurrencyCodes);

        //the texts of the choices are the resources Enums.Nop.Plugin.Payments.GoPay.Domain.UnacceptedCurrencyBehavior.{value}
        var unacceptedCurrencyBehaviors = await settings.UnacceptedCurrencyBehavior.ToSelectListAsync(false);
        var logos = await settings.Logo.ToSelectListAsync(false);
        var paymentMethodLogos = GoPayPaymentMethodLogo.Normalize(settings.PaymentMethodLogos);

        return new ConfigurationModel
        {
            ActiveStoreScopeConfiguration = storeScope,
            UseProduction = settings.UseProduction,
            TestEnvironmentActive = !storedSettings.UseProduction,
            TestGoId = settings.TestGoId,
            TestClientId = settings.TestClientId,
            TestClientSecretStored = !string.IsNullOrEmpty(storedSettings.TestClientSecret),
            ProductionGoId = settings.ProductionGoId,
            ProductionClientId = settings.ProductionClientId,
            ProductionClientSecretStored = !string.IsNullOrEmpty(storedSettings.ProductionClientSecret),
            AcceptedCurrencyCodes = acceptedCurrencyCodes,
            AvailableCurrencies = GoPayDefaults.SupportedCurrencies
                .Select(code => new SelectListItem(code, code, acceptedCurrencyCodes.Contains(code)))
                .ToList(),
            UnacceptedCurrencyBehaviorId = (int)settings.UnacceptedCurrencyBehavior,
            AvailableUnacceptedCurrencyBehaviors = unacceptedCurrencyBehaviors
                .Select(item => new SelectListItem(item.Text, item.Value))
                .ToList(),
            FallbackCurrencyCode = settings.FallbackCurrencyCode,
            AvailableFallbackCurrencies = GoPayDefaults.SupportedCurrencies
                .Select(code => new SelectListItem(code, code))
                .Prepend(new SelectListItem(string.Empty, string.Empty))
                .ToList(),
            LogoId = (int)settings.Logo,
            AvailableLogos = logos.Select(item => new SelectListItem(item.Text, item.Value)).ToList(),
            PaymentMethodLogos = paymentMethodLogos,
            AvailablePaymentMethodLogos = GoPayPaymentMethodLogo.All
                .Select(code => new SelectListItem(code, code, paymentMethodLogos.Contains(code)))
                .ToList(),
            AlertEmailEnabled = settings.AlertEmailEnabled,
            AlertEmailAddress = settings.AlertEmailAddress,
            AlertSmsEnabled = settings.AlertSmsEnabled,
            AlertSmsPhoneNumber = settings.AlertSmsPhoneNumber,
            AdditionalFee = settings.AdditionalFee,
            AdditionalFeePercentage = settings.AdditionalFeePercentage,
            DebugLog = settings.DebugLog
        };
    }

    /// <summary>
    /// Get the currencies GoPay can charge out of the passed ones
    /// </summary>
    /// <param name="currencyCodes">Currency codes</param>
    /// <returns>Currency codes as GoPay writes them, in GoPay's order</returns>
    private static List<string> GetSupportedCurrencyCodes(IEnumerable<string> currencyCodes)
    {
        var codes = (currencyCodes ?? []).Select(code => code?.Trim()).ToList();

        return GoPayDefaults.SupportedCurrencies
            .Where(supportedCode => codes.Contains(supportedCode, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    /// Get the Client Secret to store
    /// </summary>
    /// <param name="clientSecret">Client Secret the merchant typed</param>
    /// <param name="storedClientSecret">Client Secret stored so far</param>
    /// <param name="goId">GoID of the same environment</param>
    /// <param name="clientId">Client ID of the same environment</param>
    /// <returns>
    /// The typed Client Secret; the stored one when nothing was typed; nothing when the GoID and the Client ID were emptied too,
    /// which is how the credentials of an environment are removed
    /// </returns>
    private static string GetClientSecret(string clientSecret, string storedClientSecret, string goId, string clientId)
    {
        if (!string.IsNullOrWhiteSpace(clientSecret))
            return clientSecret.Trim();

        return string.IsNullOrEmpty(goId) && string.IsNullOrEmpty(clientId) ? null : storedClientSecret;
    }

    /// <summary>
    /// Write an amount GoPay works with (in minor units) with its currency
    /// </summary>
    /// <param name="amountInMinorUnits">Amount in minor units</param>
    /// <param name="currencyCode">Currency code</param>
    /// <returns>Text</returns>
    private string FormatAmount(long amountInMinorUnits, string currencyCode)
    {
        return GoPayCurrencyService.Format(_currencyService.FromMinorUnits(amountInMinorUnits), currencyCode);
    }

    /// <summary>
    /// Write JSON so that it can be read; what is not JSON stays as it is
    /// </summary>
    /// <param name="json">JSON</param>
    /// <returns>Text</returns>
    private static string FormatJson(string json)
    {
        return GoPayJson.TryParse(json, out var token) ? token.ToString(Formatting.Indented) : json;
    }

    /// <summary>
    /// Write a time of the "Technical details" page
    /// </summary>
    /// <param name="utc">Time</param>
    /// <returns>Text</returns>
    private static string FormatTime(DateTime? utc)
    {
        return utc.HasValue ? $"{utc.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC" : "-";
    }

    /// <summary>
    /// Get a text of a value of the "Technical details" page
    /// </summary>
    /// <param name="languageId">Language identifier; 0 for the built-in English text, the language of a bug report</param>
    /// <param name="name">Name of the text below "Plugins.Payments.GoPay.TechnicalDetails.Value."</param>
    /// <param name="arguments">Values for the placeholders of the text</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    private async Task<string> GetDetailTextAsync(int languageId, string name, params object[] arguments)
    {
        return await _localeService.GetTextAsync($"Plugins.Payments.GoPay.TechnicalDetails.Value.{name}", languageId, arguments);
    }

    /// <summary>
    /// Prepare the name, the state and the times of the schedule task that reads the event log
    /// </summary>
    /// <param name="languageId">Language identifier; 0 for English</param>
    /// <param name="task">Schedule task; null when the shop does not have it</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    private async Task<string> PrepareEventLogTaskAsync(int languageId, ScheduleTask task)
    {
        if (task is null)
            return await GetDetailTextAsync(languageId, "TaskMissing");

        return await GetDetailTextAsync(languageId, "Task", task.Name, await GetDetailTextAsync(languageId, task.Enabled ? "On" : "Off"),
            task.Seconds, FormatTime(task.LastStartUtc), FormatTime(task.LastEndUtc), FormatTime(task.LastSuccessUtc));
    }

    /// <summary>
    /// Prepare what is known about an account
    /// </summary>
    /// <param name="languageId">Language identifier; 0 for English</param>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="state">State of the account; null when nothing is known about it</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the names and the values, in the order they are shown
    /// </returns>
    private async Task<IList<(string Name, string Value)>> PrepareAccountValuesAsync(int languageId, GoPayCredentials credentials, GoPayAccountState state)
    {
        var accepted = state?.CredentialsAccepted ?? false ? "Yes" : state?.CredentialsCheckedOnUtc is null ? "NotChecked" : "No";

        var (keys, fetchedOnUtc) = _webhookKeyCache.Get(credentials.AccountKey);
        var webhookKeys = fetchedOnUtc is null
            ? await GetDetailTextAsync(languageId, "NotFetched")
            : await GetDetailTextAsync(languageId, "Fetched",
                keys.Any() ? string.Join(", ", keys.Select(key => key.KeyId)) : await GetDetailTextAsync(languageId, "None"), FormatTime(fetchedOnUtc));

        var values = new List<(string Name, string Value)>
        {
            ("CredentialsAccepted", await GetDetailTextAsync(languageId, accepted)),
            ("CredentialsChecked", FormatTime(state?.CredentialsCheckedOnUtc)),
            ("CredentialsError", state?.CredentialsError ?? "-"),
            ("PermissionsGranted", string.IsNullOrWhiteSpace(state?.GrantedScopes) ? "-" : state.GrantedScopes),
            ("AccessObtained", FormatTime(state?.TokenObtainedOnUtc)),
            ("AccessRunsOut", FormatTime(state?.TokenExpiresOnUtc)),
            ("EventLogRead", FormatTime(state?.EventLogReadOnUtc)),
            ("EventLogSucceeded", FormatTime(state?.EventLogSucceededOnUtc)),
            ("EventLogError", state?.EventLogError ?? "-"),
            ("EventLogCursor", FormatTime(state?.EventLogCursorUtc)),
            ("EventsProcessed", (state?.EventsProcessed ?? 0).ToString(CultureInfo.InvariantCulture)),
            ("LastNotification", FormatTime(state?.LastNotificationOnUtc)),
            ("LastWebhook", FormatTime(state?.LastWebhookOnUtc)),
            ("WebhookKeys", webhookKeys),
            ("LastRefusedWebhook", state?.LastRefusedWebhookOnUtc is null ? "-" : $"{FormatTime(state.LastRefusedWebhookOnUtc)}: {state.LastRefusedWebhookReason}")
        };

        var named = new List<(string Name, string Value)>();
        foreach (var (name, value) in values)
            named.Add((await GetDetailTextAsync(languageId, name), value));

        return named;
    }

    /// <summary>
    /// Get a value indicating whether the "Advanced" part of the configuration page is folded away for the current admin:
    /// it is, until the admin unfolds it
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the part is folded away
    /// </returns>
    private async Task<bool> IsAdvancedBlockHiddenAsync()
    {
        var customer = await _workContext.GetCurrentCustomerAsync();

        //nothing stored yet reads as null, a stored choice as "True" or "False"
        var hidden = await _genericAttributeService.GetAttributeAsync<string>(customer, GoPayDefaults.HideAdvancedBlockAttribute);

        return !bool.TryParse(hidden, out var value) || value;
    }

    /// <summary>
    /// Get the addresses webhooks are received at, one per store of a scope
    /// </summary>
    /// <param name="storeScope">Store scope selected in admin; 0 for all stores</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the addresses
    /// </returns>
    private async Task<IList<string>> GetWebhookUrlsAsync(int storeScope)
    {
        return (await _storeService.GetAllStoresAsync())
            .Where(store => storeScope == 0 || store.Id == storeScope)
            .Select(store => $"{store.Url?.TrimEnd('/')}/{GoPayDefaults.WebhookPath}")
            .Distinct()
            .ToList();
    }

    #endregion

    #region Methods

    /// <summary>
    /// Prepare the configuration model for the store scope selected in admin
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the configuration model
    /// </returns>
    public virtual async Task<ConfigurationModel> PrepareConfigurationModelAsync()
    {
        return await PrepareConfigurationModelAsync(true);
    }

    /// <summary>
    /// Prepare the configuration model for the store scope selected in admin, with or without the checklist
    /// </summary>
    /// <param name="evaluateChecklist">Whether the checklist is evaluated (which asks GoPay about the credentials)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the configuration model
    /// </returns>
    public virtual async Task<ConfigurationModel> PrepareConfigurationModelAsync(bool evaluateChecklist)
    {
        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingsProvider.GetSettingsAsync(storeScope);
        var model = await PrepareConfigurationModelAsync(settings, settings, storeScope);

        model.HideAdvancedBlock = await IsAdvancedBlockHiddenAsync();

        model.IsConfigured = _settingsProvider.GetActiveCredentials(settings) is not null;
        model.WebhookUrls = await GetWebhookUrlsAsync(storeScope);
        model.WebhookEventTypes = GoPayDefaults.EventType.Checked.ToList();

        //the checklist is evaluated when the page opens; "Check again" opens the page again
        if (evaluateChecklist)
            model.Checklist = await PrepareChecklistModelAsync(storeScope, true);
        if (storeScope == 0)
            return model;

        model.UseProduction_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.UseProduction, storeScope);
        model.TestGoId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.TestGoId, storeScope);
        model.TestClientId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.TestClientId, storeScope);
        model.TestClientSecret_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.TestClientSecret, storeScope);
        model.ProductionGoId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.ProductionGoId, storeScope);
        model.ProductionClientId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.ProductionClientId, storeScope);
        model.ProductionClientSecret_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.ProductionClientSecret, storeScope);
        model.LogoId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.Logo, storeScope);
        model.PaymentMethodLogos_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.PaymentMethodLogos, storeScope);
        model.AcceptedCurrencyCodes_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AcceptedCurrencyCodes, storeScope);
        model.UnacceptedCurrencyBehaviorId_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.UnacceptedCurrencyBehavior, storeScope);
        model.FallbackCurrencyCode_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.FallbackCurrencyCode, storeScope);
        model.AlertEmailEnabled_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AlertEmailEnabled, storeScope);
        model.AlertEmailAddress_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AlertEmailAddress, storeScope);
        model.AlertSmsEnabled_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AlertSmsEnabled, storeScope);
        model.AlertSmsPhoneNumber_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AlertSmsPhoneNumber, storeScope);
        model.AdditionalFee_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AdditionalFee, storeScope);
        model.AdditionalFeePercentage_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.AdditionalFeePercentage, storeScope);
        model.DebugLog_OverrideForStore = await _settingService.SettingExistsAsync(settings, x => x.DebugLog, storeScope);

        return model;
    }

    /// <summary>
    /// Prepare the configuration model to show a posted configuration again, when it was not saved.
    /// The values the merchant entered are kept, except the Client Secrets
    /// </summary>
    /// <param name="model">Posted configuration model</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the configuration model
    /// </returns>
    public virtual async Task<ConfigurationModel> PrepareConfigurationModelAsync(ConfigurationModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var storedSettings = await _settingsProvider.GetSettingsAsync(storeScope);

        var newModel = await PrepareConfigurationModelAsync(await PrepareSettingsAsync(model), storedSettings, storeScope);

        return newModel with
        {
            HideAdvancedBlock = await IsAdvancedBlockHiddenAsync(),
            IsConfigured = _settingsProvider.GetActiveCredentials(storedSettings) is not null,
            WebhookUrls = await GetWebhookUrlsAsync(storeScope),
            WebhookEventTypes = GoPayDefaults.EventType.Checked.ToList(),
            UseProduction_OverrideForStore = model.UseProduction_OverrideForStore,
            TestGoId_OverrideForStore = model.TestGoId_OverrideForStore,
            TestClientId_OverrideForStore = model.TestClientId_OverrideForStore,
            TestClientSecret_OverrideForStore = model.TestClientSecret_OverrideForStore,
            ProductionGoId_OverrideForStore = model.ProductionGoId_OverrideForStore,
            ProductionClientId_OverrideForStore = model.ProductionClientId_OverrideForStore,
            ProductionClientSecret_OverrideForStore = model.ProductionClientSecret_OverrideForStore,
            LogoId_OverrideForStore = model.LogoId_OverrideForStore,
            PaymentMethodLogos_OverrideForStore = model.PaymentMethodLogos_OverrideForStore,
            AcceptedCurrencyCodes_OverrideForStore = model.AcceptedCurrencyCodes_OverrideForStore,
            UnacceptedCurrencyBehaviorId_OverrideForStore = model.UnacceptedCurrencyBehaviorId_OverrideForStore,
            FallbackCurrencyCode_OverrideForStore = model.FallbackCurrencyCode_OverrideForStore,
            AlertEmailEnabled_OverrideForStore = model.AlertEmailEnabled_OverrideForStore,
            AlertEmailAddress_OverrideForStore = model.AlertEmailAddress_OverrideForStore,
            AlertSmsEnabled_OverrideForStore = model.AlertSmsEnabled_OverrideForStore,
            AlertSmsPhoneNumber_OverrideForStore = model.AlertSmsPhoneNumber_OverrideForStore,
            AdditionalFee_OverrideForStore = model.AdditionalFee_OverrideForStore,
            AdditionalFeePercentage_OverrideForStore = model.AdditionalFeePercentage_OverrideForStore,
            DebugLog_OverrideForStore = model.DebugLog_OverrideForStore
        };
    }

    /// <summary>
    /// Prepare the settings as they are once a posted configuration is saved for the store scope selected in admin.
    /// With a store selected, a value that is not overridden for the store is the one shared by all stores.
    /// A Client Secret left empty keeps the stored one
    /// </summary>
    /// <param name="model">Posted configuration model</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the settings; nothing is saved
    /// </returns>
    public virtual async Task<GoPaySettings> PrepareSettingsAsync(ConfigurationModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingsProvider.GetSettingsAsync(storeScope);
        var sharedSettings = await _settingsProvider.GetSettingsAsync(0);

        //with a store selected, the inputs of a value that is not overridden are disabled and the browser does not send them
        bool IsPosted(bool overrideForStore) => storeScope == 0 || overrideForStore;

        settings.UseProduction = IsPosted(model.UseProduction_OverrideForStore) ? model.UseProduction : sharedSettings.UseProduction;

        settings.TestGoId = IsPosted(model.TestGoId_OverrideForStore) ? model.TestGoId?.Trim() : sharedSettings.TestGoId;
        settings.TestClientId = IsPosted(model.TestClientId_OverrideForStore) ? model.TestClientId?.Trim() : sharedSettings.TestClientId;
        settings.TestClientSecret = IsPosted(model.TestClientSecret_OverrideForStore)
            ? GetClientSecret(model.TestClientSecret, settings.TestClientSecret, settings.TestGoId, settings.TestClientId)
            : sharedSettings.TestClientSecret;

        settings.ProductionGoId = IsPosted(model.ProductionGoId_OverrideForStore) ? model.ProductionGoId?.Trim() : sharedSettings.ProductionGoId;
        settings.ProductionClientId = IsPosted(model.ProductionClientId_OverrideForStore) ? model.ProductionClientId?.Trim() : sharedSettings.ProductionClientId;
        settings.ProductionClientSecret = IsPosted(model.ProductionClientSecret_OverrideForStore)
            ? GetClientSecret(model.ProductionClientSecret, settings.ProductionClientSecret, settings.ProductionGoId, settings.ProductionClientId)
            : sharedSettings.ProductionClientSecret;

        settings.Logo = !IsPosted(model.LogoId_OverrideForStore)
            ? sharedSettings.Logo
            : Enum.IsDefined(typeof(GoPayLogo), model.LogoId) ? (GoPayLogo)model.LogoId : GoPayLogo.Neutral;
        settings.PaymentMethodLogos = GoPayPaymentMethodLogo.Normalize(IsPosted(model.PaymentMethodLogos_OverrideForStore)
            ? model.PaymentMethodLogos
            : sharedSettings.PaymentMethodLogos);

        settings.AcceptedCurrencyCodes = GetSupportedCurrencyCodes(IsPosted(model.AcceptedCurrencyCodes_OverrideForStore)
            ? model.AcceptedCurrencyCodes
            : sharedSettings.AcceptedCurrencyCodes);
        settings.UnacceptedCurrencyBehavior = !IsPosted(model.UnacceptedCurrencyBehaviorId_OverrideForStore)
            ? sharedSettings.UnacceptedCurrencyBehavior
            : Enum.IsDefined(typeof(UnacceptedCurrencyBehavior), model.UnacceptedCurrencyBehaviorId)
                ? (UnacceptedCurrencyBehavior)model.UnacceptedCurrencyBehaviorId
                : UnacceptedCurrencyBehavior.DoNotOffer;
        settings.FallbackCurrencyCode = IsPosted(model.FallbackCurrencyCode_OverrideForStore)
            ? model.FallbackCurrencyCode?.Trim().ToUpperInvariant()
            : sharedSettings.FallbackCurrencyCode;

        settings.AlertEmailEnabled = IsPosted(model.AlertEmailEnabled_OverrideForStore) ? model.AlertEmailEnabled : sharedSettings.AlertEmailEnabled;
        settings.AlertEmailAddress = IsPosted(model.AlertEmailAddress_OverrideForStore) ? model.AlertEmailAddress?.Trim() : sharedSettings.AlertEmailAddress;
        settings.AlertSmsEnabled = IsPosted(model.AlertSmsEnabled_OverrideForStore) ? model.AlertSmsEnabled : sharedSettings.AlertSmsEnabled;
        settings.AlertSmsPhoneNumber = IsPosted(model.AlertSmsPhoneNumber_OverrideForStore) ? model.AlertSmsPhoneNumber?.Trim() : sharedSettings.AlertSmsPhoneNumber;

        settings.AdditionalFee = IsPosted(model.AdditionalFee_OverrideForStore) ? model.AdditionalFee : sharedSettings.AdditionalFee;
        settings.AdditionalFeePercentage = IsPosted(model.AdditionalFeePercentage_OverrideForStore)
            ? model.AdditionalFeePercentage
            : sharedSettings.AdditionalFeePercentage;
        settings.DebugLog = IsPosted(model.DebugLog_OverrideForStore) ? model.DebugLog : sharedSettings.DebugLog;

        return settings;
    }

    /// <summary>
    /// Prepare the model of a step of the quick setup for the store scope selected in admin
    /// </summary>
    /// <param name="step">Number of the step, from 1</param>
    /// <param name="configuration">Configuration to show; null for the stored one</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model
    /// </returns>
    public virtual async Task<QuickSetupModel> PrepareQuickSetupModelAsync(int step, ConfigurationModel configuration = null)
    {
        var model = new QuickSetupModel
        {
            Step = Math.Clamp(step, 1, GoPayDefaults.QuickSetupSteps),
            StepCount = GoPayDefaults.QuickSetupSteps,
            Configuration = configuration ?? await PrepareConfigurationModelAsync(false)
        };

        //no override checkboxes: with a store selected, every value of a saved step becomes a value of that store
        model.Configuration.ActiveStoreScopeConfiguration = 0;

        //the result of the setup
        if (model.Step == GoPayDefaults.QuickSetupSteps)
            model.Checklist = await PrepareChecklistModelAsync(await _storeContext.GetActiveStoreScopeConfigurationAsync(), true);

        return model;
    }

    /// <summary>
    /// Put the values a step of the quick setup posted into the stored configuration. Only the values of the step are taken;
    /// with a store selected they become values of that store
    /// </summary>
    /// <param name="step">Number of the step</param>
    /// <param name="posted">Posted configuration: only the values of the step are filled in</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the whole configuration as it is to be saved
    /// </returns>
    public virtual async Task<ConfigurationModel> MergeQuickSetupStepAsync(int step, ConfigurationModel posted)
    {
        ArgumentNullException.ThrowIfNull(posted);

        var model = await PrepareConfigurationModelAsync(false);
        switch (step)
        {
            case 1:
                model = model with
                {
                    UseProduction = posted.UseProduction,
                    UseProduction_OverrideForStore = true,
                    TestGoId = posted.TestGoId,
                    TestGoId_OverrideForStore = true,
                    TestClientId = posted.TestClientId,
                    TestClientId_OverrideForStore = true,
                    TestClientSecret = posted.TestClientSecret,
                    TestClientSecret_OverrideForStore = true,
                    ProductionGoId = posted.ProductionGoId,
                    ProductionGoId_OverrideForStore = true,
                    ProductionClientId = posted.ProductionClientId,
                    ProductionClientId_OverrideForStore = true,
                    ProductionClientSecret = posted.ProductionClientSecret,
                    ProductionClientSecret_OverrideForStore = true
                };
                break;

            case 2:
                model = model with
                {
                    AcceptedCurrencyCodes = posted.AcceptedCurrencyCodes ?? new List<string>(),
                    AcceptedCurrencyCodes_OverrideForStore = true,
                    UnacceptedCurrencyBehaviorId = posted.UnacceptedCurrencyBehaviorId,
                    UnacceptedCurrencyBehaviorId_OverrideForStore = true,
                    FallbackCurrencyCode = posted.FallbackCurrencyCode,
                    FallbackCurrencyCode_OverrideForStore = true
                };
                break;

            case 3:
                model = model with
                {
                    LogoId = posted.LogoId,
                    LogoId_OverrideForStore = true,
                    PaymentMethodLogos = posted.PaymentMethodLogos ?? new List<string>(),
                    PaymentMethodLogos_OverrideForStore = true
                };
                break;

            case 4:
                model = model with
                {
                    AlertEmailEnabled = posted.AlertEmailEnabled,
                    AlertEmailEnabled_OverrideForStore = true,
                    AlertEmailAddress = posted.AlertEmailAddress,
                    AlertEmailAddress_OverrideForStore = true,
                    AlertSmsEnabled = posted.AlertSmsEnabled,
                    AlertSmsEnabled_OverrideForStore = true,
                    AlertSmsPhoneNumber = posted.AlertSmsPhoneNumber,
                    AlertSmsPhoneNumber_OverrideForStore = true
                };
                break;
        }

        return model;
    }

    /// <summary>
    /// Prepare the model of the "Technical details" page for the store scope selected in admin: versions, each configured
    /// environment with what is known about its account, the addresses given to GoPay and the last exchanges with GoPay.
    /// No secret is part of it: not a Client Secret, not an access token, not a payment secret
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model
    /// </returns>
    public virtual async Task<TechnicalDetailsModel> PrepareTechnicalDetailsModelAsync()
    {
        //the page is in the language of the admin, the text for a bug report is in English
        var languageId = (await _workContext.GetWorkingLanguageAsync())?.Id ?? 0;
        const int reportLanguageId = 0;

        var storeScope = await _storeContext.GetActiveStoreScopeConfigurationAsync();
        var settings = await _settingsProvider.GetSettingsAsync(storeScope);
        var task = await _scheduleTaskService.GetTaskByTypeAsync(GoPayDefaults.EventLogTask.Type);
        var model = new TechnicalDetailsModel
        {
            PluginVersion = GoPayDefaults.PluginVersion,
            DocumentationRelease = GoPayDefaults.DocumentationRelease,
            NopVersion = NopVersion.FULL_VERSION,
            EventLogTask = await PrepareEventLogTaskAsync(languageId, task)
        };

        var reportedTask = await PrepareEventLogTaskAsync(reportLanguageId, task);
        var text = new StringBuilder();
        text.AppendLine($"GoPay plugin {model.PluginVersion}, GoPay documentation {model.DocumentationRelease}, nopCommerce {model.NopVersion}");
        text.AppendLine($"Event log task: {reportedTask}");

        foreach (var isProduction in new[] { false, true })
        {
            var credentials = _settingsProvider.GetCredentials(settings, isProduction);
            if (credentials is null)
                continue;

            var state = await _accountStateService.GetAsync(isProduction, credentials.GoId);
            var environment = new TechnicalDetailsModel.EnvironmentModel
            {
                IsProduction = isProduction,
                IsActive = settings.UseProduction == isProduction,
                ApiUrl = credentials.ServiceUrl,
                GoId = credentials.GoId,
                ClientId = credentials.ClientId,
                ClientSecretStored = !string.IsNullOrEmpty(credentials.ClientSecret),
                Values = await PrepareAccountValuesAsync(languageId, credentials, state)
            };
            model.Environments.Add(environment);

            text.AppendLine();
            text.AppendLine($"{(environment.IsProduction ? "Production" : "Test")} environment{(environment.IsActive ? " (in use)" : string.Empty)}");
            text.AppendLine($"API address: {environment.ApiUrl}");
            text.AppendLine($"GoID: {environment.GoId}");
            text.AppendLine($"Client ID: {environment.ClientId}");
            text.AppendLine($"Client Secret stored: {(environment.ClientSecretStored ? "yes" : "no")}");
            foreach (var (name, value) in await PrepareAccountValuesAsync(reportLanguageId, credentials, state))
                text.AppendLine($"{name}: {value}");
        }

        foreach (var store in (await _storeService.GetAllStoresAsync()).Where(store => storeScope == 0 || store.Id == storeScope))
        {
            var storeUrl = $"{store.Url?.TrimEnd('/')}/";
            model.Addresses.Add(new TechnicalDetailsModel.AddressesModel
            {
                StoreName = store.Name,
                ReturnUrl = $"{storeUrl}{GoPayDefaults.ReturnPath}",
                NotificationUrl = $"{storeUrl}{GoPayDefaults.NotificationPath}",
                WebhookUrl = $"{storeUrl}{GoPayDefaults.WebhookPath}"
            });

            text.AppendLine();
            text.AppendLine($"Store: {store.Name}");
            text.AppendLine($"Return address: {storeUrl}{GoPayDefaults.ReturnPath}");
            text.AppendLine($"Notification address: {storeUrl}{GoPayDefaults.NotificationPath}");
            text.AppendLine($"Webhook address: {storeUrl}{GoPayDefaults.WebhookPath}");
        }

        //what was recorded was redacted when it was recorded
        var exchanges = await _exchangeRepository.Table.OrderByDescending(exchange => exchange.Id).Take(GoPayDefaults.TechnicalDetailsExchanges).ToListAsync();
        text.AppendLine();
        text.AppendLine($"Last {exchanges.Count} exchanges with GoPay (newest first)");
        foreach (var exchange in exchanges)
        {
            var exchangeEnvironment = await GetDetailTextAsync(languageId, exchange.IsProduction ? "Production" : "Test");
            var exchangeModel = new TechnicalDetailsModel.ExchangeModel
            {
                CreatedOnUtc = FormatTime(exchange.CreatedOnUtc),
                Direction = await GetDetailTextAsync(languageId, $"Direction.{exchange.Direction}"),
                Environment = $"{exchangeEnvironment} {exchange.GoId}".Trim(),
                Request = $"{exchange.Method} {exchange.Path}".Trim(),
                StatusCode = exchange.StatusCode,
                DurationMilliseconds = exchange.DurationMilliseconds,
                Error = GoPayRedactor.RemoveSecrets(exchange.Error),
                RequestContent = GoPayRedactor.RemoveSecrets(exchange.RequestContent),
                ResponseContent = GoPayRedactor.RemoveSecrets(exchange.ResponseContent)
            };
            model.Exchanges.Add(exchangeModel);

            var environment = $"{(exchange.IsProduction ? "production" : "test")} {exchange.GoId}".Trim();
            text.AppendLine($"{exchangeModel.CreatedOnUtc} | {exchange.Direction} | {environment} | {exchangeModel.Request} | " +
                $"{exchange.StatusCode?.ToString() ?? "-"} | {exchange.DurationMilliseconds} ms | {exchangeModel.Error ?? "-"}");
            if (!string.IsNullOrEmpty(exchangeModel.RequestContent))
                text.AppendLine(exchangeModel.RequestContent);
            if (!string.IsNullOrEmpty(exchangeModel.ResponseContent))
                text.AppendLine(exchangeModel.ResponseContent);
        }

        model.Text = text.ToString();

        return model;
    }

    /// <summary>
    /// Prepare the model of the checklist for a store scope
    /// </summary>
    /// <param name="storeScope">Store scope selected in admin; 0 for all stores</param>
    /// <param name="contactGoPay">Whether GoPay may be contacted now</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model
    /// </returns>
    public virtual async Task<ChecklistModel> PrepareChecklistModelAsync(int storeScope, bool contactGoPay)
    {
        return new ChecklistModel
        {
            TestEnvironmentActive = !(await _settingsProvider.GetSettingsAsync(storeScope)).UseProduction,
            Items = (await _checklistService.EvaluateAsync(storeScope, contactGoPay))
                .Select(result => new ChecklistModel.ChecklistItemModel { Status = result.Status, Message = result.Message, Url = result.Url })
                .ToList()
        };
    }

    /// <summary>
    /// Prepare the model of the GoPay block of the admin order page: every GoPay payment made for the order with its
    /// identifier, date, amount, current state and refunds, and the data GoPay returned for it
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the model; null when the order has no GoPay payment
    /// </returns>
    public virtual async Task<OrderBlockModel> PrepareOrderBlockModelAsync(int orderId)
    {
        var order = await _orderService.GetOrderByIdAsync(orderId);
        if (order is null)
            return null;

        var payments = await _paymentRecordService.GetByOrderIdAsync(orderId);
        if (!payments.Any())
            return null;

        var refunds = await _refundRecordService.GetByOrderIdAsync(orderId);
        var model = new OrderBlockModel
        {
            OrderId = orderId,
            HideBlock = await _genericAttributeService.GetAttributeAsync<bool>(await _workContext.GetCurrentCustomerAsync(), GoPayDefaults.HideOrderBlockAttribute),
            CanCheckStatus = await _permissionService.AuthorizeAsync(StandardPermission.Configuration.MANAGE_PAYMENT_METHODS)
        };

        foreach (var payment in payments)
        {
            var paymentModel = new OrderBlockModel.PaymentModel
            {
                GoPayPaymentId = payment.GoPayPaymentId,
                IsProduction = payment.IsProduction,
                PaidTheOrder = string.Equals(order.CaptureTransactionId?.Trim(), payment.GoPayPaymentId, StringComparison.OrdinalIgnoreCase),
                CreatedOn = await _dateTimeHelper.ConvertToUserTimeAsync(payment.CreatedOnUtc, DateTimeKind.Utc),
                LastCheckedOn = payment.LastCheckedOnUtc.HasValue
                    ? await _dateTimeHelper.ConvertToUserTimeAsync(payment.LastCheckedOnUtc.Value, DateTimeKind.Utc)
                    : null,
                Amount = FormatAmount(payment.AmountInMinorUnits, payment.CurrencyCode),
                State = payment.State,
                PaymentInstrument = payment.PaymentInstrument,
                FailReason = payment.FailReason,
                LastResponse = FormatJson(payment.LastResponse)
            };

            foreach (var refund in refunds.Where(refund => refund.PaymentRecordId == payment.Id))
            {
                paymentModel.Refunds.Add(new OrderBlockModel.RefundModel
                {
                    GoPayRefundId = refund.GoPayRefundId,
                    CreatedOn = await _dateTimeHelper.ConvertToUserTimeAsync(refund.CreatedOnUtc, DateTimeKind.Utc),
                    Amount = FormatAmount(refund.AmountInMinorUnits, refund.CurrencyCode),
                    State = refund.State,
                    IssuedAtGoPay = refund.Origin == GoPayRefundOrigin.GoPayAccount,
                    Recorded = GoPayRefundRecordService.IsRecordedOnOrder(refund)
                });
            }

            model.Payments.Add(paymentModel);
        }

        return model;
    }

    #endregion
}

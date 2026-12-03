using Nop.Core;
using Nop.Core.Domain.Messages;
using Nop.Core.Domain.Stores;
using Nop.Services.Configuration;
using Nop.Services.Localization;
using Nop.Services.Messages;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that sends an alert to the merchant by e-mail and by SMS, and that owns the message template
/// the e-mails are made from
/// </summary>
public class GoPayAlertMessageService
{
    #region Fields

    private readonly EmailAccountSettings _emailAccountSettings;
    private readonly GoPayLocaleService _localeService;
    private readonly IEmailAccountService _emailAccountService;
    private readonly ILanguageService _languageService;
    private readonly ILocalizedEntityService _localizedEntityService;
    private readonly IMessageTemplateService _messageTemplateService;
    private readonly IMessageTokenProvider _messageTokenProvider;
    private readonly ISettingService _settingService;
    private readonly ISmsPluginManager _smsPluginManager;
    private readonly IStoreService _storeService;
    private readonly IWorkflowMessageService _workflowMessageService;

    #endregion

    #region Ctor

    public GoPayAlertMessageService(EmailAccountSettings emailAccountSettings,
        GoPayLocaleService localeService,
        IEmailAccountService emailAccountService,
        ILanguageService languageService,
        ILocalizedEntityService localizedEntityService,
        IMessageTemplateService messageTemplateService,
        IMessageTokenProvider messageTokenProvider,
        ISettingService settingService,
        ISmsPluginManager smsPluginManager,
        IStoreService storeService,
        IWorkflowMessageService workflowMessageService)
    {
        _emailAccountSettings = emailAccountSettings;
        _localeService = localeService;
        _emailAccountService = emailAccountService;
        _languageService = languageService;
        _localizedEntityService = localizedEntityService;
        _messageTemplateService = messageTemplateService;
        _messageTokenProvider = messageTokenProvider;
        _settingService = settingService;
        _smsPluginManager = smsPluginManager;
        _storeService = storeService;
        _workflowMessageService = workflowMessageService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get who the e-mails of a store's alerts go to: the configured address, without one the default e-mail account of the store
    /// </summary>
    /// <param name="settings">Settings of the store</param>
    /// <param name="store">Store</param>
    /// <param name="emailAccount">E-mail account of the message template, for a shop whose default e-mail account does not exist</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the address and the name; no address when there is none
    /// </returns>
    private async Task<(string Email, string Name)> GetRecipientAsync(GoPaySettings settings, Store store, EmailAccount emailAccount)
    {
        var emailAccountSettings = await _settingService.LoadSettingAsync<EmailAccountSettings>(store.Id);
        var recipient = await _emailAccountService.GetEmailAccountByIdAsync(emailAccountSettings.DefaultEmailAccountId) ?? emailAccount;

        return (string.IsNullOrWhiteSpace(settings.AlertEmailAddress) ? recipient?.Email : settings.AlertEmailAddress.Trim(), recipient?.DisplayName);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Queue the e-mail of an alert, made from the message template of the plugin for the store the alert is about.
    /// The merchant edits the template, switches it off and gives it another e-mail account in admin, as any other template
    /// </summary>
    /// <param name="message">What the alert says</param>
    /// <param name="settings">Settings of the store the alert is about</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the number of e-mails queued
    /// </returns>
    public virtual async Task<int> SendEmailAsync(GoPayAlertMessage message, GoPaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.AlertEmailEnabled)
            return 0;

        //an alert about no store (an account that serves several) is sent in the name of the first store
        var store = (message.StoreId.HasValue ? await _storeService.GetStoreByIdAsync(message.StoreId.Value) : null)
            ?? (await _storeService.GetAllStoresAsync()).FirstOrDefault();
        if (store is null)
            return 0;

        var languageId = await _workflowMessageService.EnsureLanguageIsActiveAsync(await _localeService.GetMerchantLanguageIdAsync(store.Id), store.Id);
        var queued = 0;
        foreach (var messageTemplate in await _workflowMessageService.GetActiveMessageTemplatesAsync(GoPayDefaults.AlertMessageTemplateName, store.Id))
        {
            var emailAccount = await _workflowMessageService.GetEmailAccountOfMessageTemplateAsync(messageTemplate, languageId);

            //only tokens that need no customer and no request: an alert is also raised by a notification and by the schedule task
            var tokens = new List<Token>
            {
                new(GoPayDefaults.AlertToken.Code, message.AlertCode),
                new(GoPayDefaults.AlertToken.Message, message.Sentence),
                new(GoPayDefaults.AlertToken.Store, message.Store),
                new(GoPayDefaults.AlertToken.Order, message.Order),
                new(GoPayDefaults.AlertToken.PaymentId, message.GoPayPaymentId),
                new(GoPayDefaults.AlertToken.Details, message.GoPayDetails)
            };
            await _messageTokenProvider.AddStoreTokensAsync(tokens, store, emailAccount, languageId);

            var (toEmail, toName) = await GetRecipientAsync(settings, store, emailAccount);
            if (string.IsNullOrWhiteSpace(toEmail))
                continue;

            await _workflowMessageService.SendNotificationAsync(messageTemplate, emailAccount, languageId, tokens, toEmail, toName);
            queued++;
        }

        return queued;
    }

    /// <summary>
    /// Send the SMS of an alert through the SMS provider that is active for the store. Without one nothing is sent.
    /// The text names the alert, the store and the order number and carries no personal data
    /// </summary>
    /// <param name="message">What the alert says</param>
    /// <param name="settings">Settings of the store the alert is about</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the provider took the message
    /// </returns>
    public virtual async Task<bool> SendSmsAsync(GoPayAlertMessage message, GoPaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(settings);

        if (!settings.AlertSmsEnabled || string.IsNullOrWhiteSpace(settings.AlertSmsPhoneNumber))
            return false;

        //nopCommerce's own SMS service works with the current customer and the current store; an alert has neither
        var provider = await _smsPluginManager.LoadPrimaryPluginAsync(null, message.StoreId ?? 0);
        if (provider is null)
            return false;

        var text = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.AlertMessages.Sms", message.StoreId ?? 0,
            message.AlertCode, message.StoreName, message.OrderNumber);

        //a provider tells about a failure with an exception or with its result
        if (!await provider.SendSmsAsync(settings.AlertSmsPhoneNumber.Trim(), text))
            throw new NopException("The SMS provider did not send the message.");

        return true;
    }

    /// <summary>
    /// Add the message template of the alert e-mails unless the shop has it: English, with the Czech text for the Czech languages.
    /// A template that exists is never changed, so what the merchant edited stays
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task InstallTemplateAsync()
    {
        if ((await _messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName)).Any())
            return;

        var emailAccount = await _emailAccountService.GetEmailAccountByIdAsync(_emailAccountSettings.DefaultEmailAccountId)
            ?? (await _emailAccountService.GetAllEmailAccountsAsync()).FirstOrDefault();
        if (emailAccount is null)
            return;

        var english = GoPayLocaleService.LoadResources("en");
        var messageTemplate = new MessageTemplate
        {
            Name = GoPayDefaults.AlertMessageTemplateName,
            Subject = english["Plugins.Payments.GoPay.AlertMessages.Email.Subject"],
            Body = english["Plugins.Payments.GoPay.AlertMessages.Email.Body"],
            IsActive = true,
            EmailAccountId = emailAccount.Id
        };
        await _messageTemplateService.InsertMessageTemplateAsync(messageTemplate);

        var czech = GoPayLocaleService.LoadResources(GoPayDefaults.CzechLanguageCode);
        foreach (var language in await _languageService.GetAllLanguagesAsync(true))
        {
            if (!string.Equals(language.UniqueSeoCode, GoPayDefaults.CzechLanguageCode, StringComparison.OrdinalIgnoreCase))
                continue;

            if (czech.TryGetValue("Plugins.Payments.GoPay.AlertMessages.Email.Subject", out var subject))
                await _localizedEntityService.SaveLocalizedValueAsync(messageTemplate, template => template.Subject, subject, language.Id);
            if (czech.TryGetValue("Plugins.Payments.GoPay.AlertMessages.Email.Body", out var body))
                await _localizedEntityService.SaveLocalizedValueAsync(messageTemplate, template => template.Body, body, language.Id);
        }
    }

    /// <summary>
    /// Delete the message template of the alert e-mails
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task UninstallTemplateAsync()
    {
        foreach (var messageTemplate in await _messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName))
            await _messageTemplateService.DeleteMessageTemplateAsync(messageTemplate);
    }

    #endregion
}

using Nop.Core.Domain.Messages;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Messages;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "the alerts that are switched on can reach the merchant"
/// </summary>
public class AlertChannelsChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly IEmailAccountService _emailAccountService;
    private readonly IMessageTemplateService _messageTemplateService;
    private readonly ISettingService _settingService;
    private readonly ISmsPluginManager _smsPluginManager;

    #endregion

    #region Ctor

    public AlertChannelsChecklistItem(IEmailAccountService emailAccountService,
        IMessageTemplateService messageTemplateService,
        ISettingService settingService,
        ISmsPluginManager smsPluginManager,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _emailAccountService = emailAccountService;
        _messageTemplateService = messageTemplateService;
        _settingService = settingService;
        _smsPluginManager = smsPluginManager;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings
    /// </returns>
    public override async Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context)
    {
        var results = new List<GoPayChecklistResult>();
        var settings = context.Settings;
        if (settings.AlertEmailEnabled)
        {
            var templates = await _messageTemplateService.GetMessageTemplatesByNameAsync(GoPayDefaults.AlertMessageTemplateName);
            if (!templates.Any(template => template.IsActive))
            {
                results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.MessageTemplates, "Alerts.NoTemplate",
                    GoPayDefaults.AlertMessageTemplateName));
            }
            else if (string.IsNullOrWhiteSpace(settings.AlertEmailAddress))
            {
                //without an address of their own the alerts go to the default e-mail account of the shop
                var emailAccountSettings = await _settingService.LoadSettingAsync<EmailAccountSettings>(context.StoreScope);
                var emailAccount = await _emailAccountService.GetEmailAccountByIdAsync(emailAccountSettings.DefaultEmailAccountId);
                if (string.IsNullOrWhiteSpace(emailAccount?.Email))
                    results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ConfigurationPart.Alerts, "Alerts.NoEmailAddress"));
            }
        }

        if (settings.AlertSmsEnabled)
        {
            if (string.IsNullOrWhiteSpace(settings.AlertSmsPhoneNumber))
                results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ConfigurationPart.Alerts, "Alerts.NoPhoneNumber"));
            else if (await _smsPluginManager.LoadPrimaryPluginAsync(null, context.StoreScope) is null)
                results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.SmsProviders, "Alerts.NoSmsProvider"));
        }

        if (!settings.AlertEmailEnabled && !settings.AlertSmsEnabled)
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, GoPayDefaults.AdminPath.ConfigurationPart.Alerts, "Alerts.LogOnly"));
        else if (!results.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Alerts.Ok"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 90;

    #endregion
}

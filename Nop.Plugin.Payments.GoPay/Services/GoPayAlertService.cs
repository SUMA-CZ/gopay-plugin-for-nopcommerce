using Nop.Core.Domain.Logging;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that alerts the merchant when a human must act
/// </summary>
public class GoPayAlertService
{
    #region Fields

    private readonly GoPayAlertMessageService _alertMessageService;
    private readonly GoPayAlertRecordService _alertRecordService;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly ILogger _logger;
    private readonly IStoreService _storeService;

    /// <summary>
    /// What is written in place of a value the alert does not have
    /// </summary>
    private const string NO_VALUE = "-";

    #endregion

    #region Ctor

    public GoPayAlertService(GoPayAlertMessageService alertMessageService,
        GoPayAlertRecordService alertRecordService,
        GoPayLocaleService localeService,
        GoPaySettingsProvider settingsProvider,
        ILogger logger,
        IStoreService storeService)
    {
        _alertMessageService = alertMessageService;
        _alertRecordService = alertRecordService;
        _localeService = localeService;
        _settingsProvider = settingsProvider;
        _logger = logger;
        _storeService = storeService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get the plain sentence of an alert: the one the caller gave, otherwise the general one of the alert code,
    /// in the default language of the store
    /// </summary>
    /// <param name="alertCode">Alert code</param>
    /// <param name="context">What the alert is about</param>
    /// <param name="storeId">Store identifier; null when the alert is about no store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the sentence; empty when there is none
    /// </returns>
    private async Task<string> GetSentenceAsync(string alertCode, GoPayAlertContext context, int? storeId)
    {
        if (!string.IsNullOrWhiteSpace(context?.Message))
            return GoPayRedactor.RemoveSecrets(context.Message.Trim());

        try
        {
            var resourceName = $"Plugins.Payments.GoPay.Alerts.{alertCode}";
            var sentence = await _localeService.GetMerchantTextAsync(resourceName, storeId ?? 0);

            //a code without a text of its own gets no sentence
            return resourceName.Equals(sentence, StringComparison.OrdinalIgnoreCase) ? string.Empty : sentence?.Trim();
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// Get the name of a store
    /// </summary>
    /// <param name="storeId">Store identifier; null when the alert is about no store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the name; null when it is not known
    /// </returns>
    private async Task<string> GetStoreNameAsync(int? storeId)
    {
        if (!storeId.HasValue)
            return null;

        try
        {
            return (await _storeService.GetStoreByIdAsync(storeId.Value))?.Name?.Trim();
        }
        catch
        {
            //the identifier alone is enough to find the store
            return null;
        }
    }

    /// <summary>
    /// Get the key of the cause of an alert: the code, the store and what tells this cause from the others.
    /// An alert about a state of the shop or of the account is one cause per store, whatever order met it
    /// </summary>
    /// <param name="alertCode">Alert code</param>
    /// <param name="context">What the alert is about</param>
    /// <param name="storeId">Store identifier</param>
    /// <returns>Key</returns>
    private static string GetAlertKey(string alertCode, GoPayAlertContext context, int? storeId)
    {
        var key = context?.Key?.Trim();
        if (string.IsNullOrEmpty(key) && !GoPayDefaults.AlertCode.CauseCodes.Contains(alertCode))
            key = context?.GoPayPaymentId?.Trim() ?? context?.Order?.Id.ToString();

        key = $"{alertCode}:{storeId?.ToString() ?? NO_VALUE}:{key}";

        return key.Length <= GoPayDefaults.ColumnLength.AlertKey ? key : key[..GoPayDefaults.ColumnLength.AlertKey];
    }

    /// <summary>
    /// Record the occurrence and decide whether the merchant is alerted now.
    /// "Payments cannot be created" needs <see cref="GoPayDefaults.CreateFailureCount"/> failures within <see cref="GoPayDefaults.CreateFailureWindow"/>;
    /// "event log unreadable" needs failures that last <see cref="GoPayDefaults.EventLogUnreadableAfter"/>; every other alert is raised at once.
    /// The same cause is not alerted again within <see cref="GoPayDefaults.AlertRepeatInterval"/>, except rejected credentials,
    /// which their callers report only when the rejection is news
    /// </summary>
    /// <param name="alertCode">Alert code</param>
    /// <param name="context">What the alert is about</param>
    /// <param name="message">The alert as written</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the merchant is to be alerted
    /// </returns>
    private async Task<bool> RecordAsync(string alertCode, GoPayAlertContext context, GoPayAlertMessage message)
    {
        var (minimumCount, countWindow, minimumDuration) = alertCode switch
        {
            GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING => (CreateFailureCount, (TimeSpan?)GoPayDefaults.CreateFailureWindow, (TimeSpan?)null),
            GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE => (1, null, EventLogUnreadableAfter),
            _ => (1, (TimeSpan?)null, (TimeSpan?)null)
        };
        var repeatInterval = alertCode == GoPayDefaults.AlertCode.CREDENTIALS_REJECTED ? TimeSpan.Zero : GoPayDefaults.AlertRepeatInterval;

        return await _alertRecordService.RecordAsync(new GoPayAlert
        {
            AlertKey = GetAlertKey(alertCode, context, message.StoreId),
            AlertCode = alertCode,
            StoreId = message.StoreId,
            OrderId = context?.Order?.Id,
            GoPayPaymentId = context?.GoPayPaymentId?.Trim(),
            Message = message.Sentence,
            GoPayDetails = message.GoPayDetails
        }, minimumCount, countWindow, minimumDuration, repeatInterval);
    }

    /// <summary>
    /// Write to the system log that a channel of an alert failed
    /// </summary>
    /// <param name="channel">Channel</param>
    /// <param name="alertCode">Alert code</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogChannelFailureAsync(string channel, string alertCode, Exception exception)
    {
        try
        {
            await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} The alert '{alertCode}' could not be sent by {channel}. {exception.Message}", exception);
        }
        catch
        {
            //ignored
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Raise an alert. The occurrence is recorded with its cause; when the merchant is to be alerted now (see the thresholds
    /// and the repeat interval in <see cref="GoPayDefaults"/>) the alert goes to the system log as one entry
    /// "[GoPay] Alert [code]: sentence Store: ... Order: ... GoPay payment: ... GoPay: ..." at the level the code has
    /// (see <see cref="GoPayDefaults.AlertCode"/>), then by e-mail and by SMS when the settings of the store say so.
    /// An occurrence the merchant is not alerted about is written to the system log as an ordinary entry of the plugin.
    /// A channel that fails affects neither the caller nor the other channels: this method never throws
    /// </summary>
    /// <param name="alertCode">Alert code, one of <see cref="GoPayDefaults.AlertCode"/></param>
    /// <param name="context">What the alert is about</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task RaiseAsync(string alertCode, GoPayAlertContext context)
    {
        GoPayAlertMessage message;
        string text;
        LogLevel logLevel;
        try
        {
            var order = context?.Order;
            var storeId = context?.StoreId ?? order?.StoreId;
            var storeName = await GetStoreNameAsync(storeId);
            message = new GoPayAlertMessage
            {
                AlertCode = alertCode,
                Sentence = await GetSentenceAsync(alertCode, context, storeId),
                StoreId = storeId,
                StoreName = storeName ?? (storeId.HasValue ? $"ID {storeId}" : NO_VALUE),
                Store = !storeId.HasValue ? NO_VALUE : string.IsNullOrWhiteSpace(storeName) ? $"ID {storeId}" : $"{storeName} (ID {storeId})",
                OrderNumber = order is null ? NO_VALUE : order.CustomOrderNumber,
                Order = order is null ? NO_VALUE : $"{order.CustomOrderNumber} (ID {order.Id})",
                GoPayPaymentId = string.IsNullOrWhiteSpace(context?.GoPayPaymentId) ? NO_VALUE : context.GoPayPaymentId.Trim(),
                GoPayDetails = string.IsNullOrWhiteSpace(context?.GoPayDetails) ? NO_VALUE : GoPayRedactor.RemoveSecrets(context.GoPayDetails.Trim())
            };

            //the order of the parts is documented behaviour: tools that forward the system log rely on it
            text = $"{(string.IsNullOrEmpty(message.Sentence) ? string.Empty : $" {message.Sentence}")}" +
                $" Store: {message.Store} Order: {message.Order} GoPay payment: {message.GoPayPaymentId} GoPay: {message.GoPayDetails}";
            logLevel = GoPayDefaults.AlertCode.WarningCodes.Contains(alertCode) ? LogLevel.Warning : LogLevel.Error;
        }
        catch
        {
            //the alert could not even be written down; whatever raised it goes on
            return;
        }

        //a record that cannot be written must not silence the alert
        var raise = true;
        try
        {
            raise = await RecordAsync(alertCode, context, message);
        }
        catch
        {
            //ignored
        }

        //system log. No customer: an entry bound to the guest of a request without cookies would be deleted together with that guest
        try
        {
            await _logger.InsertLogAsync(logLevel, raise
                ? $"{GoPayDefaults.AlertPrefix} [{alertCode}]:{text}"
                : $"{GoPayDefaults.LogPrefix}{text}");
        }
        catch
        {
            //the entry could not be written; the other channels are still tried
        }

        if (!raise)
            return;

        GoPaySettings settings;
        try
        {
            settings = await _settingsProvider.GetSettingsAsync(message.StoreId ?? 0);
        }
        catch
        {
            return;
        }

        //e-mail
        try
        {
            await _alertMessageService.SendEmailAsync(message, settings);
        }
        catch (Exception exception)
        {
            await LogChannelFailureAsync("e-mail", alertCode, exception);
        }

        //SMS
        try
        {
            await _alertMessageService.SendSmsAsync(message, settings);
        }
        catch (Exception exception)
        {
            await LogChannelFailureAsync("SMS", alertCode, exception);
        }
    }

    /// <summary>
    /// Record that the cause of an alert is over, so that its next occurrence counts from the start.
    /// Used for a cause that lasts: the event log that can be read again
    /// </summary>
    /// <param name="alertCode">Alert code</param>
    /// <param name="storeId">Store identifier; null when the alert is about no store</param>
    /// <param name="key">What tells this cause from others of the same code</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task ResolveAsync(string alertCode, int? storeId = null, string key = null)
    {
        try
        {
            await _alertRecordService.ResolveAsync(GetAlertKey(alertCode, new GoPayAlertContext { Key = key }, storeId));
        }
        catch
        {
            //the cause stays open; nothing else depends on it
        }
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the number of failed payment creations in one window from which the merchant is alerted
    /// </summary>
    protected virtual int CreateFailureCount => GoPayDefaults.CreateFailureCount;

    /// <summary>
    /// Gets the time the event log has to be unreadable before the merchant is alerted
    /// </summary>
    protected virtual TimeSpan EventLogUnreadableAfter => GoPayDefaults.EventLogUnreadableAfter;

    #endregion
}

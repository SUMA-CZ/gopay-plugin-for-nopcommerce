using Nop.Core.Domain.Logging;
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

    private readonly GoPayLocaleService _localeService;
    private readonly ILogger _logger;
    private readonly IStoreService _storeService;

    /// <summary>
    /// What is written in place of a value the alert does not have
    /// </summary>
    private const string NO_VALUE = "-";

    #endregion

    #region Ctor

    public GoPayAlertService(GoPayLocaleService localeService,
        ILogger logger,
        IStoreService storeService)
    {
        _localeService = localeService;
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
    /// Get the name and the identifier of a store, as they are written into an alert
    /// </summary>
    /// <param name="storeId">Store identifier; null when the alert is about no store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the text
    /// </returns>
    private async Task<string> DescribeStoreAsync(int? storeId)
    {
        if (!storeId.HasValue)
            return NO_VALUE;

        string name = null;
        try
        {
            name = (await _storeService.GetStoreByIdAsync(storeId.Value))?.Name;
        }
        catch
        {
            //the identifier alone is enough to find the store
        }

        return string.IsNullOrWhiteSpace(name) ? $"ID {storeId}" : $"{name.Trim()} (ID {storeId})";
    }

    #endregion

    #region Methods

    /// <summary>
    /// Raise an alert: one entry in the system log
    /// "GoPay alert [code]: sentence Store: ... Order: ... GoPay payment: ... GoPay: ..."
    /// at the level the code has (see <see cref="GoPayDefaults.AlertCode"/>).
    /// A channel that fails affects neither the caller nor the other channels: this method never throws
    /// </summary>
    /// <param name="alertCode">Alert code, one of <see cref="GoPayDefaults.AlertCode"/></param>
    /// <param name="context">What the alert is about</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task RaiseAsync(string alertCode, GoPayAlertContext context)
    {
        //system log
        try
        {
            var order = context?.Order;
            var storeId = context?.StoreId ?? order?.StoreId;

            var sentence = await GetSentenceAsync(alertCode, context, storeId);
            var store = await DescribeStoreAsync(storeId);
            var orderNumber = order is null ? NO_VALUE : $"{order.CustomOrderNumber} (ID {order.Id})";
            var goPayPaymentId = string.IsNullOrWhiteSpace(context?.GoPayPaymentId) ? NO_VALUE : context.GoPayPaymentId.Trim();
            var goPayDetails = string.IsNullOrWhiteSpace(context?.GoPayDetails) ? NO_VALUE : GoPayRedactor.RemoveSecrets(context.GoPayDetails.Trim());

            //the prefix, the code and the order of the parts are documented behaviour: tools that forward the system log rely on them
            var message = $"{GoPayDefaults.AlertPrefix} [{alertCode}]:{(string.IsNullOrEmpty(sentence) ? string.Empty : $" {sentence}")}" +
                $" Store: {store} Order: {orderNumber} GoPay payment: {goPayPaymentId} GoPay: {goPayDetails}";
            var logLevel = GoPayDefaults.AlertCode.WarningCodes.Contains(alertCode) ? LogLevel.Warning : LogLevel.Error;

            //no customer: an entry bound to the guest of a request without cookies would be deleted together with that guest
            await _logger.InsertLogAsync(logLevel, message);
        }
        catch
        {
            //the alert could not be written; whatever raised it goes on
        }
    }

    #endregion
}

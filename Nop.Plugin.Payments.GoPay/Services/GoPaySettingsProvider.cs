using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Configuration;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the one way to get the plugin settings and the credentials made of them. The settings are always loaded
/// for an explicit store: the order's store for anything about an existing order, the current store in checkout,
/// the selected scope in admin
/// </summary>
public class GoPaySettingsProvider
{
    #region Fields

    private readonly ISettingService _settingService;
    private readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public GoPaySettingsProvider(ISettingService settingService,
        IStoreService storeService)
    {
        _settingService = settingService;
        _storeService = storeService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the settings of a store
    /// </summary>
    /// <param name="storeId">Store identifier; 0 to load the values shared by all stores</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the settings; a value not overridden for the store is the shared one
    /// </returns>
    public virtual async Task<GoPaySettings> GetSettingsAsync(int storeId)
    {
        return await _settingService.LoadSettingAsync<GoPaySettings>(storeId);
    }

    /// <summary>
    /// Get the credentials of one environment from settings
    /// </summary>
    /// <param name="settings">Settings</param>
    /// <param name="isProduction">Whether to get the credentials of the production environment; otherwise of the test environment</param>
    /// <returns>Credentials; null when the GoID, the Client ID or the Client Secret of the environment is not filled in</returns>
    public virtual GoPayCredentials GetCredentials(GoPaySettings settings, bool isProduction)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var (goId, clientId, clientSecret) = isProduction
            ? (settings.ProductionGoId, settings.ProductionClientId, settings.ProductionClientSecret)
            : (settings.TestGoId, settings.TestClientId, settings.TestClientSecret);

        if (string.IsNullOrWhiteSpace(goId) || string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
            return null;

        return new GoPayCredentials(isProduction, goId.Trim(), clientId.Trim(), clientSecret, settings.DebugLog);
    }

    /// <summary>
    /// Get the credentials of the active environment from settings
    /// </summary>
    /// <param name="settings">Settings</param>
    /// <returns>Credentials; null when the plugin is not configured for the active environment</returns>
    public virtual GoPayCredentials GetActiveCredentials(GoPaySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        return GetCredentials(settings, settings.UseProduction);
    }

    /// <summary>
    /// Get the credentials for a payment that exists already. A payment is always handled with the environment and the GoID
    /// it was created with, also after the merchant switched the environment or changed the credentials.
    /// The settings of the store are searched first, then the settings of the other stores
    /// </summary>
    /// <param name="storeId">Identifier of the store the order was placed in</param>
    /// <param name="isProduction">Whether the payment was created in the production environment; otherwise in the test environment</param>
    /// <param name="goId">GoID the payment was created with</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the credentials; null when credentials for that environment and GoID are no longer stored
    /// </returns>
    public virtual Task<GoPayCredentials> GetCredentialsAsync(int storeId, bool isProduction, string goId)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get the credentials of every distinct GoPay account (environment and GoID) found in the shared settings
    /// and in the settings of each store
    /// </summary>
    /// <param name="activeOnly">Whether to get only the accounts of the environment that is active in the respective store</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the credentials, one per account
    /// </returns>
    public virtual Task<IList<GoPayCredentials>> GetAllCredentialsAsync(bool activeOnly = false)
    {
        throw new NotImplementedException();
    }

    #endregion
}

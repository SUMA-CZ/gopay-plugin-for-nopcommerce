using Nop.Plugin.Payments.GoPay.Services.Checklist;
using Nop.Services.Localization;
using Nop.Services.Logging;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service of the checklist, which tells the merchant whether the plugin and the shop around it
/// are set up so that payments work. Every known way to set them up wrongly is an item of it
/// </summary>
public class GoPayChecklistService
{
    #region Fields

    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly IEnumerable<IGoPayChecklistItem> _items;
    private readonly ILocalizationService _localizationService;
    private readonly ILogger _logger;
    private readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public GoPayChecklistService(GoPaySettingsProvider settingsProvider,
        IEnumerable<IGoPayChecklistItem> items,
        ILocalizationService localizationService,
        ILogger logger,
        IStoreService storeService)
    {
        _settingsProvider = settingsProvider;
        _items = items;
        _localizationService = localizationService;
        _logger = logger;
        _storeService = storeService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Evaluate the checklist for a store scope. An item that cannot be evaluated becomes a warning that says so;
    /// the other items are evaluated all the same. GoPay is contacted only when the caller allows it:
    /// when the configuration page opens and on "Check again", never in the background
    /// </summary>
    /// <param name="storeScope">Store scope selected in admin; 0 for all stores</param>
    /// <param name="contactGoPay">Whether the items that need GoPay may contact it now</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings, in the order of the items
    /// </returns>
    public virtual async Task<IList<GoPayChecklistResult>> EvaluateAsync(int storeScope, bool contactGoPay)
    {
        var settings = await _settingsProvider.GetSettingsAsync(storeScope);
        var stores = await _storeService.GetAllStoresAsync();
        var context = new GoPayChecklistContext
        {
            StoreScope = storeScope,
            Settings = settings,
            Credentials = _settingsProvider.GetCredentials(settings, settings.UseProduction),
            Stores = stores.Where(store => storeScope == 0 || store.Id == storeScope).ToList(),
            ContactGoPay = contactGoPay
        };

        var results = new List<GoPayChecklistResult>();
        foreach (var item in _items.OrderBy(item => item.Order))
        {
            try
            {
                results.AddRange(await item.CheckAsync(context));
            }
            catch (Exception exception)
            {
                results.Add(new GoPayChecklistResult(GoPayChecklistStatus.Warning, string.Format(
                    await _localizationService.GetResourceAsync("Plugins.Payments.GoPay.Checklist.ItemFailed"), exception.Message)));
                await _logger.WarningAsync($"{GoPayDefaults.LogPrefix}: The checklist item {item.GetType().Name} could not be evaluated. {exception.Message}", exception);
            }
        }

        return results;
    }

    #endregion
}

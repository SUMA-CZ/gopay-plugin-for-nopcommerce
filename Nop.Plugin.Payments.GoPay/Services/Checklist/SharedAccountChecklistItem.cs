using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "stores that share a GoPay account use the same credentials"
/// </summary>
public class SharedAccountChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public SharedAccountChecklistItem(GoPaySettingsProvider settingsProvider,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService,
        IStoreService storeService) : base(dateTimeHelper, localizationService)
    {
        _settingsProvider = settingsProvider;
        _storeService = storeService;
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
        //every store, whatever scope is selected: GoPay's verdict on the credentials of one store counts for all that share its account
        var stores = new List<(string Name, GoPayCredentials Credentials)>();
        foreach (var store in await _storeService.GetAllStoresAsync())
        {
            var credentials = _settingsProvider.GetActiveCredentials(await _settingsProvider.GetSettingsAsync(store.Id));
            if (credentials is not null)
                stores.Add((store.Name, credentials));
        }

        var results = new List<GoPayChecklistResult>();
        foreach (var account in stores.GroupBy(store => store.Credentials.AccountKey, StringComparer.OrdinalIgnoreCase))
        {
            if (account.Select(store => (store.Credentials.ClientId, store.Credentials.ClientSecret)).Distinct().Count() == 1)
                continue;

            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ConfigurationPart.Connection, "SharedAccount.Different",
                account.First().Credentials.GoId, string.Join(", ", account.Select(store => store.Name))));
        }

        if (!results.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "SharedAccount.Ok"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 15;

    #endregion
}

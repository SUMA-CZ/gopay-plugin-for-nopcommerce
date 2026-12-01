using Nop.Core.Domain.Catalog;
using Nop.Core.Domain.Payments;
using Nop.Services.Configuration;
using Nop.Services.Customers;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.Payments;
using Nop.Services.Stores;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "the payment option is active in nopCommerce, and for whom it is limited"
/// </summary>
public class PaymentMethodChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly ICustomerService _customerService;
    private readonly IPaymentPluginManager _paymentPluginManager;
    private readonly ISettingService _settingService;
    private readonly IStoreService _storeService;

    #endregion

    #region Ctor

    public PaymentMethodChecklistItem(ICustomerService customerService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService,
        IPaymentPluginManager paymentPluginManager,
        ISettingService settingService,
        IStoreService storeService) : base(dateTimeHelper, localizationService)
    {
        _customerService = customerService;
        _paymentPluginManager = paymentPluginManager;
        _settingService = settingService;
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
        var results = new List<GoPayChecklistResult>();

        var paymentSettings = await _settingService.LoadSettingAsync<PaymentSettings>(context.StoreScope);
        var active = paymentSettings.ActivePaymentMethodSystemNames?.Contains(GoPayDefaults.SystemName, StringComparer.OrdinalIgnoreCase) ?? false;
        if (!active)
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.PaymentMethods, "Method.Inactive"));

            return results;
        }

        results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Method.Active"));

        //the limits are in the description of the plugin (Configuration - Local plugins - Edit)
        var descriptor = (await _paymentPluginManager.LoadPluginBySystemNameAsync(GoPayDefaults.SystemName))?.PluginDescriptor;
        var roleIds = descriptor?.LimitedToCustomerRoles ?? new List<int>();
        var storeIds = descriptor?.LimitedToStores ?? new List<int>();
        var limitedToRoles = false;

        if (storeIds.Any())
        {
            var names = new List<string>();
            foreach (var storeId in storeIds)
                names.Add((await _storeService.GetStoreByIdAsync(storeId))?.Name ?? $"ID {storeId}");
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, GoPayDefaults.AdminPath.Plugins, "Method.LimitedToStores", string.Join(", ", names)));
        }

        if (roleIds.Any())
        {
            var names = new List<string>();
            foreach (var roleId in roleIds)
                names.Add((await _customerService.GetCustomerRoleByIdAsync(roleId))?.Name ?? $"ID {roleId}");

            //nopCommerce ignores the roles of a plugin while access control is switched off, which is how it is installed
            var catalogSettings = await _settingService.LoadSettingAsync<CatalogSettings>(context.StoreScope);
            limitedToRoles = !catalogSettings.IgnoreAcl;
            results.Add(limitedToRoles
                ? await ResultAsync(GoPayChecklistStatus.Ok, GoPayDefaults.AdminPath.Plugins, "Method.LimitedToRoles", string.Join(", ", names))
                : await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.CatalogSettings, "Method.RolesIgnored", string.Join(", ", names)));
        }

        var paymentMethod = await _paymentPluginManager.LoadPluginBySystemNameAsync(GoPayDefaults.SystemName);
        var restrictedCountries = paymentMethod is null ? 0 : (await _paymentPluginManager.GetRestrictedCountryIdsAsync(paymentMethod)).Count;
        if (restrictedCountries > 0)
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, GoPayDefaults.AdminPath.PaymentRestrictions, "Method.RestrictedCountries", restrictedCountries));

        //real customers on the test gateway
        if (!context.Settings.UseProduction && !limitedToRoles)
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Plugins, "Method.TestForEveryone"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 20;

    #endregion
}

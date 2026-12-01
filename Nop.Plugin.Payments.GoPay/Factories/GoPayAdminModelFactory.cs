using Nop.Core;
using Nop.Plugin.Payments.GoPay.Models.Admin;

namespace Nop.Plugin.Payments.GoPay.Factories;

/// <summary>
/// Represents the factory of the models of the admin pages
/// </summary>
public class GoPayAdminModelFactory
{
    #region Fields

    private readonly IStoreContext _storeContext;

    #endregion

    #region Ctor

    public GoPayAdminModelFactory(IStoreContext storeContext)
    {
        _storeContext = storeContext;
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
        return new ConfigurationModel
        {
            ActiveStoreScopeConfiguration = await _storeContext.GetActiveStoreScopeConfigurationAsync()
        };
    }

    #endregion
}

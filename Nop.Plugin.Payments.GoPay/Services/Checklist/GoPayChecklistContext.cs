using Nop.Core.Domain.Stores;
using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents what the checklist is evaluated for
/// </summary>
public class GoPayChecklistContext
{
    /// <summary>
    /// Gets or sets the store scope selected in admin; 0 for all stores
    /// </summary>
    public int StoreScope { get; set; }

    /// <summary>
    /// Gets or sets the settings of the plugin for the store scope
    /// </summary>
    public GoPaySettings Settings { get; set; }

    /// <summary>
    /// Gets or sets the credentials of the environment in use; null when they are not filled in
    /// </summary>
    public GoPayCredentials Credentials { get; set; }

    /// <summary>
    /// Gets or sets the stores the scope covers
    /// </summary>
    public IList<Store> Stores { get; set; } = new List<Store>();

    /// <summary>
    /// Gets or sets a value indicating whether the items that need GoPay may contact it now
    /// </summary>
    public bool ContactGoPay { get; set; }
}

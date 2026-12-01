using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents the configuration model
/// </summary>
public record ConfigurationModel : BaseNopModel
{
    #region Properties

    public int ActiveStoreScopeConfiguration { get; set; }

    #endregion
}

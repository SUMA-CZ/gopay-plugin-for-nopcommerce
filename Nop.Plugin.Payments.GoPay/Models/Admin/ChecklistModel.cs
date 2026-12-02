using Nop.Plugin.Payments.GoPay.Services.Checklist;
using Nop.Web.Framework.Models;

namespace Nop.Plugin.Payments.GoPay.Models.Admin;

/// <summary>
/// Represents the checklist as the admin pages show it
/// </summary>
public record ChecklistModel : BaseNopModel
{
    #region Properties

    /// <summary>
    /// Gets or sets the findings, in the order of the checklist
    /// </summary>
    public IList<ChecklistItemModel> Items { get; set; } = new List<ChecklistItemModel>();

    /// <summary>
    /// Gets or sets a value indicating whether the test environment is active
    /// </summary>
    public bool TestEnvironmentActive { get; set; }

    /// <summary>
    /// Gets a value indicating whether every item is OK
    /// </summary>
    public bool AllOk => Items.All(item => item.Status == GoPayChecklistStatus.Ok);

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents one finding of the checklist
    /// </summary>
    public record ChecklistItemModel : BaseNopModel
    {
        /// <summary>
        /// Gets or sets how the item stands
        /// </summary>
        public GoPayChecklistStatus Status { get; set; }

        /// <summary>
        /// Gets or sets the sentence for the merchant
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// Gets or sets the address of the admin page where it is fixed, relative to the application; null when there is none
        /// </summary>
        public string Url { get; set; }
    }

    #endregion
}

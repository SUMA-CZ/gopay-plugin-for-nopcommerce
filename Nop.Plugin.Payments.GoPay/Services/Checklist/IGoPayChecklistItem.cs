

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents an item of the checklist: one way the plugin or the shop around it can be set up wrongly.
/// An item only reads; it never changes a setting of nopCommerce
/// </summary>
public interface IGoPayChecklistItem
{
    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    int Order { get; }

    /// <summary>
    /// Evaluate the item
    /// </summary>
    /// <param name="context">What the checklist is evaluated for</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the findings; at least one
    /// </returns>
    Task<IList<GoPayChecklistResult>> CheckAsync(GoPayChecklistContext context);
}

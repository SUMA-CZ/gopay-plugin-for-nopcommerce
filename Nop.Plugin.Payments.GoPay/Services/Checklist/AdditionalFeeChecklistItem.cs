using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "no fee is charged for the payment method"
/// </summary>
public class AdditionalFeeChecklistItem : GoPayChecklistItem
{
    #region Ctor

    public AdditionalFeeChecklistItem(IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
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
        results.Add(context.Settings.AdditionalFee > decimal.Zero
            ? await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ConfigurationPart.Advanced, "Fee.Set")
            : await ResultAsync(GoPayChecklistStatus.Ok, null, "Fee.None"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 100;

    #endregion
}

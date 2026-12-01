using Nop.Core.Domain.Payments;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "customers can pay an unpaid order again from their order page"
/// </summary>
public class RePostChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly ISettingService _settingService;

    #endregion

    #region Ctor

    public RePostChecklistItem(ISettingService settingService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _settingService = settingService;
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
        results.Add(paymentSettings.AllowRePostingPayments
            ? await ResultAsync(GoPayChecklistStatus.Ok, null, "RePost.Ok")
            : await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.RePostSetting, "RePost.Off"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 80;

    #endregion
}

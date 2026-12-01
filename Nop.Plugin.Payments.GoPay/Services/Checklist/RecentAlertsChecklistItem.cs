using Nop.Services.Helpers;
using Nop.Services.Localization;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "no alert was raised in the last days"
/// </summary>
public class RecentAlertsChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly GoPayAlertRecordService _alertRecordService;

    #endregion

    #region Ctor

    public RecentAlertsChecklistItem(GoPayAlertRecordService alertRecordService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _alertRecordService = alertRecordService;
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
        var alerts = await _alertRecordService.GetRaisedSinceAsync(DateTime.UtcNow.AddDays(-GoPayDefaults.ChecklistAlertDays));
        foreach (var alert in alerts.Where(alert => context.StoreScope == 0 || alert.StoreId is null || alert.StoreId == context.StoreScope))
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Log, "RecentAlerts.Alert",
                await FormatTimeAsync(alert.LastRaisedOnUtc ?? alert.LastOccurredOnUtc), alert.AlertCode, alert.Message));
        }

        if (!results.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "RecentAlerts.None", GoPayDefaults.ChecklistAlertDays));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 110;

    #endregion
}

using Nop.Core.Domain.Orders;
using Nop.Services.Configuration;
using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "nopCommerce does not cancel unpaid orders while their payment can still arrive"
/// </summary>
public class AutoCancelChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly IScheduleTaskService _scheduleTaskService;
    private readonly ISettingService _settingService;

    #endregion

    #region Ctor

    public AutoCancelChecklistItem(IScheduleTaskService scheduleTaskService,
        ISettingService settingService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _scheduleTaskService = scheduleTaskService;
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
        //auto-cancel works only while its own task runs
        var task = await _scheduleTaskService.GetTaskByTypeAsync(GoPayDefaults.AutoCancelTaskType);
        foreach (var store in context.Stores)
        {
            var orderSettings = await _settingService.LoadSettingAsync<OrderSettings>(store.Id);
            if (!(task?.Enabled ?? false) || !orderSettings.AutoCancelEnabled ||
                (orderSettings.AutoCancelIgnoredPaymentMethods?.Contains(GoPayDefaults.SystemName) ?? false))
            {
                continue;
            }

            var delay = TimeSpan.FromMinutes(orderSettings.AutoCancelDelay);
            if (delay < GoPayDefaults.PaymentLifetime)
            {
                results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.OrderSettings, "AutoCancel.ShorterThanPayment",
                    store.Name, orderSettings.AutoCancelDelay));
            }
            else if (delay < GoPayDefaults.BankTransferWait)
            {
                results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.OrderSettings, "AutoCancel.ShorterThanBankTransfer",
                    store.Name, orderSettings.AutoCancelDelay, (int)GoPayDefaults.BankTransferWait.TotalDays));
            }
        }

        if (!results.Any())
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "AutoCancel.Ok"));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 70;

    #endregion
}

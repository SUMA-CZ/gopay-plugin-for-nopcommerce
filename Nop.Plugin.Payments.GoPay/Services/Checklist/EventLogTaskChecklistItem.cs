using Nop.Services.Helpers;
using Nop.Services.Localization;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Payments.GoPay.Services.Checklist;

/// <summary>
/// Represents the checklist item "the task that reads the event log is switched on and its last run succeeded"
/// </summary>
public class EventLogTaskChecklistItem : GoPayChecklistItem
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly IScheduleTaskService _scheduleTaskService;

    #endregion

    #region Ctor

    public EventLogTaskChecklistItem(GoPayAccountStateService accountStateService,
        IScheduleTaskService scheduleTaskService,
        IDateTimeHelper dateTimeHelper,
        ILocalizationService localizationService) : base(dateTimeHelper, localizationService)
    {
        _accountStateService = accountStateService;
        _scheduleTaskService = scheduleTaskService;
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
        var task = await _scheduleTaskService.GetTaskByTypeAsync(GoPayDefaults.EventLogTask.Type);
        if (task is null || !task.Enabled)
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Problem, GoPayDefaults.AdminPath.ScheduleTasks, task is null ? "Task.Missing" : "Task.Disabled",
                GoPayDefaults.EventLogTask.Name));

            return results;
        }

        //a run that did not succeed ends later than the last success; a task that never ran has neither time
        var (periods, shortestPeriod) = GoPayDefaults.EventLogTaskOverdue;
        if (task.LastSuccessUtc is null)
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ScheduleTasks, "Task.NeverSucceeded", task.Name));
        else if (task.LastEndUtc > task.LastSuccessUtc.Value.AddSeconds(1) || task.LastSuccessUtc < DateTime.UtcNow.AddSeconds(-periods * Math.Max(task.Seconds, shortestPeriod)))
        {
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.ScheduleTasks, "Task.Failing", task.Name,
                await FormatTimeAsync(task.LastSuccessUtc.Value)));
        }
        else
            results.Add(await ResultAsync(GoPayChecklistStatus.Ok, null, "Task.Ok", task.Name, await FormatTimeAsync(task.LastSuccessUtc.Value)));

        //what the last read of the account in use ended with
        var state = context.Credentials is null ? null : await _accountStateService.GetAsync(context.Credentials.IsProduction, context.Credentials.GoId);
        if (!string.IsNullOrWhiteSpace(state?.EventLogError))
            results.Add(await ResultAsync(GoPayChecklistStatus.Warning, GoPayDefaults.AdminPath.Log, "Task.ReadError", state.EventLogError));

        return results;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the position of the item in the checklist
    /// </summary>
    public override int Order => 50;

    #endregion
}

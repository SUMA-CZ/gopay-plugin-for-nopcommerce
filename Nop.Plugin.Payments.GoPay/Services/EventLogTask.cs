using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the schedule task that reads GoPay's event log
/// </summary>
public class EventLogTask : IScheduleTask
{
    #region Fields

    private readonly GoPayEventService _eventService;

    #endregion

    #region Ctor

    public EventLogTask(GoPayEventService eventService)
    {
        _eventService = eventService;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Execute task
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task ExecuteAsync()
    {
        await _eventService.ReadEventLogAsync();
    }

    #endregion
}

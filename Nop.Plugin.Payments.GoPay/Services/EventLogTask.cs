using Nop.Core;
using Nop.Services.Customers;
using Nop.Services.ScheduleTasks;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the schedule task that reads GoPay's event log
/// </summary>
public class EventLogTask : IScheduleTask
{
    #region Fields

    private readonly GoPayEventService _eventService;
    private readonly GoPayExchangeRecorder _exchangeRecorder;
    private readonly ICustomerService _customerService;
    private readonly IWorkContext _workContext;

    #endregion

    #region Ctor

    public EventLogTask(GoPayEventService eventService,
        GoPayExchangeRecorder exchangeRecorder,
        ICustomerService customerService,
        IWorkContext workContext)
    {
        _eventService = eventService;
        _exchangeRecorder = exchangeRecorder;
        _customerService = customerService;
        _workContext = workContext;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Execute task
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public async Task ExecuteAsync()
    {
        //a scheduled run has this customer already; "Run now" in admin runs the task in the request of the administrator
        await _workContext.SetCurrentCustomerAsync(await _customerService.GetOrCreateBackgroundTaskUserAsync());

        //the task is also the housekeeping of the record of the exchanges with GoPay; a failure there does not throw
        await _exchangeRecorder.PruneAsync();

        //throws when the event log of an account could not be read: only then nopCommerce shows the run as failed
        await _eventService.ReadEventLogAsync();
    }

    #endregion
}

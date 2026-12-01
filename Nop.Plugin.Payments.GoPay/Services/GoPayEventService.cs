using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that reads GoPay's event log and acts on the events not seen yet
/// </summary>
public class GoPayEventService
{
    #region Fields

    private readonly GoPayHttpClient _goPayHttpClient;

    #endregion

    #region Ctor

    public GoPayEventService(GoPayHttpClient goPayHttpClient)
    {
        _goPayHttpClient = goPayHttpClient;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Read the event log of every GoPay account found in the settings of the stores or on a payment that is still open.
    /// For each account the events since the stored cursor less <see cref="GoPayDefaults.EventLogCursorMargin"/> are read to the last page,
    /// the events not seen yet are stored and only then the cursor moves. After that every stored event that was not processed
    /// leads to one status check per payment; an event that could not be processed stays unprocessed for the next run.
    /// Throws at the end when the log of an account could not be read, so that the schedule task shows the failure
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task ReadEventLogAsync()
    {
        //nothing is read until package 1.10 implements it
        return Task.CompletedTask;
    }

    #endregion
}

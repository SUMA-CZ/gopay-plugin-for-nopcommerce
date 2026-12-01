using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the GoPay events the plugin has seen
/// </summary>
public class GoPayEventRecordService
{
    #region Fields

    private readonly IRepository<GoPayEvent> _eventRepository;

    #endregion

    #region Ctor

    public GoPayEventRecordService(IRepository<GoPayEvent> eventRepository)
    {
        _eventRepository = eventRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Store an event unless an event with the same GoPay identifier is stored already
    /// </summary>
    /// <param name="goPayEvent">Event</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the event was stored; false when it was seen before
    /// </returns>
    public virtual Task<bool> TryInsertAsync(GoPayEvent goPayEvent)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get an event by the identifier GoPay gave
    /// </summary>
    /// <param name="eventId">GoPay event identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the event; null when it was not seen
    /// </returns>
    public virtual Task<GoPayEvent> GetByEventIdAsync(string eventId)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get the stored events that were not processed yet
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the events, oldest first
    /// </returns>
    public virtual Task<IList<GoPayEvent>> GetUnprocessedAsync()
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Mark an event as processed
    /// </summary>
    /// <param name="goPayEvent">Event</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task MarkProcessedAsync(GoPayEvent goPayEvent)
    {
        throw new NotImplementedException();
    }

    #endregion
}

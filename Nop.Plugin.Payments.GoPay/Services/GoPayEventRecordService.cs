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
    public virtual async Task<bool> TryInsertAsync(GoPayEvent goPayEvent)
    {
        ArgumentNullException.ThrowIfNull(goPayEvent);
        ArgumentException.ThrowIfNullOrWhiteSpace(goPayEvent.EventId, nameof(goPayEvent));

        //the event log is read with an overlap, so most events were seen before; reading first spares the database a failing insert.
        //The read decides nothing when it finds no row: then the insert does
        if (await GetByEventIdAsync(goPayEvent.EventId) is not null)
            return false;

        if (goPayEvent.ReceivedOnUtc == default)
            goPayEvent.ReceivedOnUtc = DateTime.UtcNow;

        try
        {
            await _eventRepository.InsertAsync(goPayEvent, false);

            return true;
        }
        catch
        {
            //each database driver reports a duplicate key with its own exception, so the row is looked for instead:
            //it exists - the event came through another channel meanwhile; it does not exist - the insert failed for another reason
            if (await GetByEventIdAsync(goPayEvent.EventId) is null)
                throw;

            return false;
        }
    }

    /// <summary>
    /// Get an event by the identifier GoPay gave
    /// </summary>
    /// <param name="eventId">GoPay event identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the event; null when it was not seen
    /// </returns>
    public virtual async Task<GoPayEvent> GetByEventIdAsync(string eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return null;

        return await _eventRepository.Table.FirstOrDefaultAsync(goPayEvent => goPayEvent.EventId == eventId);
    }

    /// <summary>
    /// Get the stored events that were not processed yet
    /// </summary>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the events, oldest first
    /// </returns>
    public virtual async Task<IList<GoPayEvent>> GetUnprocessedAsync()
    {
        return await _eventRepository.GetAllAsync(query => query
            .Where(goPayEvent => goPayEvent.ProcessedOnUtc == null)
            .OrderBy(goPayEvent => goPayEvent.OccurredOnUtc)
            .ThenBy(goPayEvent => goPayEvent.Id), null);
    }

    /// <summary>
    /// Mark an event as processed
    /// </summary>
    /// <param name="goPayEvent">Event</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task MarkProcessedAsync(GoPayEvent goPayEvent)
    {
        ArgumentNullException.ThrowIfNull(goPayEvent);

        //the time of the first processing is kept
        if (goPayEvent.ProcessedOnUtc is not null)
            return;

        goPayEvent.ProcessedOnUtc = DateTime.UtcNow;
        await _eventRepository.UpdateAsync(goPayEvent, false);
    }

    #endregion
}

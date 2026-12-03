using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service for the records of the alerts and their causes
/// </summary>
public class GoPayAlertRecordService
{
    #region Fields

    private readonly IRepository<GoPayAlert> _alertRepository;

    #endregion

    #region Ctor

    public GoPayAlertRecordService(IRepository<GoPayAlert> alertRepository)
    {
        _alertRepository = alertRepository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get the record of a cause, inserting it when the cause occurs for the first time
    /// </summary>
    /// <param name="occurrence">What occurred</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the stored record
    /// </returns>
    protected virtual async Task<GoPayAlert> GetOrInsertAsync(GoPayAlert occurrence)
    {
        var alert = await GetByKeyAsync(occurrence.AlertKey);
        if (alert is not null)
            return alert;

        try
        {
            alert = new GoPayAlert { AlertKey = occurrence.AlertKey, AlertCode = occurrence.AlertCode, LastOccurredOnUtc = DateTime.UtcNow };
            await _alertRepository.InsertAsync(alert, false);

            return alert;
        }
        catch
        {
            //each database driver reports a duplicate key with its own exception, so the row is looked for instead:
            //it exists - another request recorded the same cause meanwhile; it does not exist - the insert failed for another reason
            alert = await GetByKeyAsync(occurrence.AlertKey);
            if (alert is null)
                throw;

            return alert;
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Record that a cause of an alert occurred and decide whether the merchant is alerted now
    /// </summary>
    /// <param name="occurrence">What occurred: the key, the code and what the alert is about</param>
    /// <param name="minimumCount">Number of occurrences in one run from which the merchant is alerted</param>
    /// <param name="countWindow">Time after which a run of occurrences starts anew; null when a run lasts until the cause is over</param>
    /// <param name="minimumDuration">Time a run has to last before the merchant is alerted; null for at once</param>
    /// <param name="repeatInterval">Time within which the merchant is not alerted about the same cause again</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the merchant is to be alerted
    /// </returns>
    public virtual async Task<bool> RecordAsync(GoPayAlert occurrence, int minimumCount, TimeSpan? countWindow, TimeSpan? minimumDuration, TimeSpan repeatInterval)
    {
        ArgumentNullException.ThrowIfNull(occurrence);
        ArgumentException.ThrowIfNullOrWhiteSpace(occurrence.AlertKey, nameof(occurrence));

        var utcNow = DateTime.UtcNow;
        var alert = await GetOrInsertAsync(occurrence);
        alert.StoreId = occurrence.StoreId;
        alert.OrderId = occurrence.OrderId;
        alert.GoPayPaymentId = occurrence.GoPayPaymentId;
        alert.Message = occurrence.Message;
        alert.GoPayDetails = occurrence.GoPayDetails;
        alert.OccurredCount++;
        alert.LastOccurredOnUtc = utcNow;

        if (alert.StreakStartedOnUtc is null || (countWindow.HasValue && utcNow - alert.StreakStartedOnUtc > countWindow))
        {
            alert.StreakStartedOnUtc = utcNow;
            alert.StreakCount = 0;
        }

        alert.StreakCount++;

        var raise = alert.StreakCount >= minimumCount &&
            (minimumDuration is null || utcNow - alert.StreakStartedOnUtc >= minimumDuration) &&
            (alert.LastRaisedOnUtc is null || utcNow - alert.LastRaisedOnUtc >= repeatInterval);
        if (raise)
        {
            alert.RaisedCount++;
            alert.FirstRaisedOnUtc ??= utcNow;
            alert.LastRaisedOnUtc = utcNow;
        }

        await _alertRepository.UpdateAsync(alert, false);

        return raise;
    }

    /// <summary>
    /// Record that a cause is over: its next occurrence starts a new run
    /// </summary>
    /// <param name="alertKey">Key of the cause</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task ResolveAsync(string alertKey)
    {
        var alert = await GetByKeyAsync(alertKey);
        if (alert?.StreakStartedOnUtc is null)
            return;

        alert.StreakStartedOnUtc = null;
        alert.StreakCount = 0;
        await _alertRepository.UpdateAsync(alert, false);
    }

    /// <summary>
    /// Get the record of a cause
    /// </summary>
    /// <param name="alertKey">Key of the cause</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the record; null when the cause never occurred
    /// </returns>
    public virtual async Task<GoPayAlert> GetByKeyAsync(string alertKey)
    {
        if (string.IsNullOrWhiteSpace(alertKey))
            return null;

        return await _alertRepository.Table.FirstOrDefaultAsync(alert => alert.AlertKey == alertKey);
    }

    /// <summary>
    /// Get the alerts the merchant got since a time
    /// </summary>
    /// <param name="sinceUtc">Time</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the alerts, newest first
    /// </returns>
    public virtual async Task<IList<GoPayAlert>> GetRaisedSinceAsync(DateTime sinceUtc)
    {
        return await _alertRepository.Table
            .Where(alert => alert.LastRaisedOnUtc != null && alert.LastRaisedOnUtc >= sinceUtc)
            .OrderByDescending(alert => alert.LastRaisedOnUtc)
            .ToListAsync();
    }

    #endregion
}

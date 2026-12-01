using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents an alert for the merchant and what is known about its cause: one row per cause (see <see cref="AlertKey"/>),
/// kept so that the same alert is not raised again for every customer, and shown in the checklist
/// </summary>
public class GoPayAlert : BaseEntity
{
    /// <summary>
    /// Gets or sets the key of the cause: the alert code, the store and what the alert is about (unique)
    /// </summary>
    public string AlertKey { get; set; }

    /// <summary>
    /// Gets or sets the alert code, one of <see cref="GoPayDefaults.AlertCode"/>
    /// </summary>
    public string AlertCode { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the store, when the alert is about one
    /// </summary>
    public int? StoreId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the order the cause was last seen with
    /// </summary>
    public int? OrderId { get; set; }

    /// <summary>
    /// Gets or sets the GoPay payment identifier the cause was last seen with
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets the plain sentence of the last occurrence
    /// </summary>
    public string Message { get; set; }

    /// <summary>
    /// Gets or sets GoPay's own values of the last occurrence
    /// </summary>
    public string GoPayDetails { get; set; }

    /// <summary>
    /// Gets or sets the number of times the cause occurred, alerted or not
    /// </summary>
    public int OccurredCount { get; set; }

    /// <summary>
    /// Gets or sets the date and time the cause last occurred
    /// </summary>
    public DateTime LastOccurredOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the current run of occurrences started; null when the cause is over
    /// </summary>
    public DateTime? StreakStartedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the number of occurrences in the current run
    /// </summary>
    public int StreakCount { get; set; }

    /// <summary>
    /// Gets or sets the number of times the merchant was alerted
    /// </summary>
    public int RaisedCount { get; set; }

    /// <summary>
    /// Gets or sets the date and time the merchant was alerted first; null when never
    /// </summary>
    public DateTime? FirstRaisedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the merchant was alerted last; null when never
    /// </summary>
    public DateTime? LastRaisedOnUtc { get; set; }
}

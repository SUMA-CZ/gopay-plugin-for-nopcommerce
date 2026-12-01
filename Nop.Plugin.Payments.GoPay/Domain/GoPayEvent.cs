using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents a GoPay event the plugin has seen
/// </summary>
public class GoPayEvent : BaseEntity
{
    /// <summary>
    /// Gets or sets the event identifier given by GoPay (unique)
    /// </summary>
    public string EventId { get; set; }

    /// <summary>
    /// Gets or sets the event type, as the string GoPay sent
    /// </summary>
    public string Type { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event occurred at GoPay
    /// </summary>
    public DateTime OccurredOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the GoPay payment identifier the event carries
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets the GoPay refund identifier the event carries
    /// </summary>
    public string GoPayRefundId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the channel the event came through
    /// </summary>
    public int SourceId { get; set; }

    /// <summary>
    /// Gets or sets the channel the event came through
    /// </summary>
    public GoPayEventSource Source
    {
        get => (GoPayEventSource)SourceId;
        set => SourceId = (int)value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the event belongs to the production environment; otherwise to the test environment
    /// </summary>
    public bool IsProduction { get; set; }

    /// <summary>
    /// Gets or sets the GoID the event belongs to
    /// </summary>
    public string GoId { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event was stored
    /// </summary>
    public DateTime ReceivedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event was processed; null while it waits for processing
    /// </summary>
    public DateTime? ProcessedOnUtc { get; set; }
}

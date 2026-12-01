using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents a recorded exchange with GoPay: a request sent to GoPay with its answer, or a notification or webhook received.
/// Secrets are never stored; customer contact data are masked
/// </summary>
public class GoPayExchange : BaseEntity
{
    /// <summary>
    /// Gets or sets the date and time of the exchange
    /// </summary>
    public DateTime CreatedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the kind of the exchange
    /// </summary>
    public int DirectionId { get; set; }

    /// <summary>
    /// Gets or sets the kind of the exchange
    /// </summary>
    public GoPayExchangeDirection Direction
    {
        get => (GoPayExchangeDirection)DirectionId;
        set => DirectionId = (int)value;
    }

    /// <summary>
    /// Gets or sets a value indicating whether the exchange belongs to the production environment; otherwise to the test environment
    /// </summary>
    public bool IsProduction { get; set; }

    /// <summary>
    /// Gets or sets the GoID
    /// </summary>
    public string GoId { get; set; }

    /// <summary>
    /// Gets or sets the HTTP method
    /// </summary>
    public string Method { get; set; }

    /// <summary>
    /// Gets or sets the path of the request, with the query string
    /// </summary>
    public string Path { get; set; }

    /// <summary>
    /// Gets or sets the HTTP status of the answer; null when there was no answer
    /// </summary>
    public int? StatusCode { get; set; }

    /// <summary>
    /// Gets or sets the duration in milliseconds
    /// </summary>
    public int DurationMilliseconds { get; set; }

    /// <summary>
    /// Gets or sets the order identifier, when it is known
    /// </summary>
    public int? OrderId { get; set; }

    /// <summary>
    /// Gets or sets the GoPay payment identifier, when it is known
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets GoPay's error answer in full, or what went wrong when there was no answer
    /// </summary>
    public string Error { get; set; }

    /// <summary>
    /// Gets or sets the content of the request; stored only while the debug log is on
    /// </summary>
    public string RequestContent { get; set; }

    /// <summary>
    /// Gets or sets the content of the answer; stored only while the debug log is on
    /// </summary>
    public string ResponseContent { get; set; }
}

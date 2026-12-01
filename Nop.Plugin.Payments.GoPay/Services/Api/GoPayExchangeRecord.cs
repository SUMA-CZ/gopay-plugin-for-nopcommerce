using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents one exchange with GoPay as handed to <see cref="IGoPayExchangeRecorder"/>
/// </summary>
public class GoPayExchangeRecord
{
    /// <summary>
    /// Gets or sets the date and time of the exchange
    /// </summary>
    public DateTime CreatedOnUtc { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Gets or sets the kind of the exchange
    /// </summary>
    public GoPayExchangeDirection Direction { get; set; }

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
    /// Gets or sets GoPay's error answer in full, or what went wrong when there was no answer; always kept
    /// </summary>
    public string Error { get; set; }

    /// <summary>
    /// Gets or sets the content of the request: the first line, the headers, an empty line and the body
    /// </summary>
    public string RequestContent { get; set; }

    /// <summary>
    /// Gets or sets the content of the answer: the status line, the headers, an empty line and the body
    /// </summary>
    public string ResponseContent { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the content is to be kept (the debug log is on)
    /// </summary>
    public bool RecordContent { get; set; }
}

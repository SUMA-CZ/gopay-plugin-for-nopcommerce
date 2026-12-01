namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents an alert as it is written for the merchant: the same parts go to the system log, the e-mail and the SMS
/// </summary>
public class GoPayAlertMessage
{
    /// <summary>
    /// Gets or sets the alert code
    /// </summary>
    public string AlertCode { get; set; }

    /// <summary>
    /// Gets or sets the plain sentence
    /// </summary>
    public string Sentence { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the store; null when the alert is about no store
    /// </summary>
    public int? StoreId { get; set; }

    /// <summary>
    /// Gets or sets the name of the store
    /// </summary>
    public string StoreName { get; set; }

    /// <summary>
    /// Gets or sets the name and the identifier of the store, as written into the alert
    /// </summary>
    public string Store { get; set; }

    /// <summary>
    /// Gets or sets the order number
    /// </summary>
    public string OrderNumber { get; set; }

    /// <summary>
    /// Gets or sets the number and the identifier of the order, as written into the alert
    /// </summary>
    public string Order { get; set; }

    /// <summary>
    /// Gets or sets the GoPay payment identifier
    /// </summary>
    public string GoPayPaymentId { get; set; }

    /// <summary>
    /// Gets or sets GoPay's own values
    /// </summary>
    public string GoPayDetails { get; set; }
}

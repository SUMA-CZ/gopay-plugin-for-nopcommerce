namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the result of a refund request: whether GoPay accepted it, and the sentence for the merchant
/// </summary>
public class GoPayRefundRequestResult
{
    /// <summary>
    /// Gets or sets a value indicating whether GoPay accepted the request. The order is changed later, when GoPay confirms the refund.
    /// False when the request was not sent, GoPay refused it, or it is not known whether GoPay took it
    /// </summary>
    public bool Accepted { get; set; }

    /// <summary>
    /// Gets or sets the sentence for the merchant: the amount and GoPay's refund identifier when accepted; otherwise why not
    /// </summary>
    public string Message { get; set; }
}

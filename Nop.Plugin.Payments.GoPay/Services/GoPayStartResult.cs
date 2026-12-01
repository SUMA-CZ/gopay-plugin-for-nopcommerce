using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the result of starting the payment of an order
/// </summary>
public class GoPayStartResult
{
    /// <summary>
    /// Gets or sets a value indicating whether there is a payment the customer can pay on the gateway
    /// </summary>
    public bool Success { get; set; }

    /// <summary>
    /// Gets or sets the address the customer is sent to: the gateway on success, the "payment failed" page of the plugin otherwise
    /// </summary>
    public string RedirectUrl { get; set; }

    /// <summary>
    /// Gets or sets the record of the payment to pay: a new one, or the one the customer continues with; null on failure
    /// </summary>
    public GoPayPayment Payment { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the customer continues with a payment created earlier
    /// </summary>
    public bool Continued { get; set; }
}

using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Domain;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the result of a status check
/// </summary>
public class GoPaySyncResult
{
    /// <summary>
    /// Gets or sets how the status check ended
    /// </summary>
    public GoPaySyncOutcome Outcome { get; set; }

    /// <summary>
    /// Gets or sets the record of the payment after the check; null when the shop does not know the payment
    /// </summary>
    public GoPayPayment Payment { get; set; }

    /// <summary>
    /// Gets or sets the order of the payment, as it is after the check; null when the shop does not know the payment
    /// </summary>
    public Order Order { get; set; }

    /// <summary>
    /// Gets or sets the payment state GoPay reported, as the string GoPay sent; null when GoPay was not asked
    /// </summary>
    public string State { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether GoPay reports a failed attempt to pay (decides between
    /// "payment failed" and "payment cancelled" for a cancelled payment)
    /// </summary>
    public bool ChargeFailed { get; set; }
}

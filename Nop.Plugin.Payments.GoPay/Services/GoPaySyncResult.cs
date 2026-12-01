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
    /// Gets or sets the reason why the status check did not end as <see cref="GoPaySyncOutcome.Synchronized"/>
    /// </summary>
    public GoPaySyncFailure Failure { get; set; }

    /// <summary>
    /// Gets a value indicating whether the check was not made for a reason that repeating the signal does not change:
    /// the credentials the payment was created with are no longer stored, or GoPay does not know the payment.
    /// Every other check that was not made is worth repeating
    /// </summary>
    public bool IsPermanentFailure => Outcome == GoPaySyncOutcome.NotChecked &&
        Failure is GoPaySyncFailure.CredentialsMissing or GoPaySyncFailure.PaymentNotFound;

    /// <summary>
    /// Gets or sets the record of the payment after the check; null when the shop does not know the payment
    /// (or the check failed before the record was read)
    /// </summary>
    public GoPayPayment Payment { get; set; }

    /// <summary>
    /// Gets or sets the order of the payment, read from the database during the check, as it is after the check;
    /// null when the shop does not know the payment. Use it instead of an order loaded before the check
    /// </summary>
    public Order Order { get; set; }

    /// <summary>
    /// Gets or sets the state of the payment after the check, as the string GoPay sent; null when GoPay was not asked
    /// or its answer was refused
    /// </summary>
    public string State { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether GoPay reports a failed attempt to pay (decides between
    /// "payment failed" and "payment cancelled" for a cancelled payment)
    /// </summary>
    public bool ChargeFailed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this check changed anything: a new state of the payment was stored,
    /// a note was written to the order or the order was marked as paid
    /// </summary>
    public bool Changed { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether this check marked the order as paid
    /// </summary>
    public bool MarkedAsPaid { get; set; }

    /// <summary>
    /// Gets or sets the sentence for the merchant that says why the check ended as <see cref="GoPaySyncOutcome.NotChecked"/>
    /// or <see cref="GoPaySyncOutcome.Refused"/>, with GoPay's own values; null otherwise. It is not meant for a customer
    /// </summary>
    public string Message { get; set; }
}

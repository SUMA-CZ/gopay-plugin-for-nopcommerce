namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents how a status check ended
/// </summary>
public enum GoPaySyncOutcome
{
    /// <summary>
    /// The shop does not know the payment; nothing happened
    /// </summary>
    UnknownPayment = 0,

    /// <summary>
    /// The order could not be brought in step now and the signal should come again: GoPay could not be asked or refused
    /// to answer (unreachable, credentials no longer stored or rejected, payment not known to GoPay), another request
    /// is marking the order as paid and was not seen to finish, or the check failed inside the shop.
    /// Nothing changed on the order; <see cref="GoPaySyncResult.Failure"/> tells which it was and
    /// <see cref="GoPaySyncResult.IsPermanentFailure"/> whether repeating the signal can help
    /// </summary>
    NotChecked = 1,

    /// <summary>
    /// The plugin refused to act: the payment GoPay reports does not match its order, or (GoPay is then not asked at all)
    /// the order belongs to another payment method or no longer exists; nothing changed on the order
    /// </summary>
    Refused = 2,

    /// <summary>
    /// GoPay answered and the order is in step with the payment
    /// </summary>
    Synchronized = 3
}

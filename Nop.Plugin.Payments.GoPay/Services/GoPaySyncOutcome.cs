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
    /// GoPay could not be asked or refused to answer (unreachable, credentials no longer stored or rejected,
    /// payment not known to GoPay); nothing changed and the signal should come again
    /// </summary>
    NotChecked = 1,

    /// <summary>
    /// GoPay answered, but the plugin refused to act: the payment does not match its order,
    /// or the order belongs to another payment method; nothing changed on the order
    /// </summary>
    Refused = 2,

    /// <summary>
    /// GoPay answered and the order is in step with the payment
    /// </summary>
    Synchronized = 3
}

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents the kind of a recorded exchange with GoPay
/// </summary>
public enum GoPayExchangeDirection
{
    /// <summary>
    /// A request sent to GoPay and its answer
    /// </summary>
    Request = 0,

    /// <summary>
    /// A notification received from GoPay
    /// </summary>
    Notification = 1,

    /// <summary>
    /// A webhook received from GoPay
    /// </summary>
    Webhook = 2
}

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents the channel a GoPay event came through
/// </summary>
public enum GoPayEventSource
{
    /// <summary>
    /// Read from the event log
    /// </summary>
    EventLog = 0,

    /// <summary>
    /// Received as a webhook
    /// </summary>
    Webhook = 1
}

using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the addresses GoPay uses to hand a payment back to the shop
/// </summary>
public class PaymentCallback
{
    #region Properties

    /// <summary>
    /// Gets or sets the address the customer's browser is sent to at the end of the payment on the gateway
    /// </summary>
    [JsonProperty(PropertyName = "return_url")]
    public string ReturnUrl { get; set; }

    /// <summary>
    /// Gets or sets the address that receives a notification whenever the payment changes its state
    /// </summary>
    [JsonProperty(PropertyName = "notification_url")]
    public string NotificationUrl { get; set; }

    #endregion
}

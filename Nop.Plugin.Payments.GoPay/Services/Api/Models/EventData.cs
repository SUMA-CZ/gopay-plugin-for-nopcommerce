using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the identifiers an event carries
/// </summary>
public class EventData
{
    #region Properties

    /// <summary>
    /// Gets or sets the identifier of the payment
    /// </summary>
    [JsonProperty(PropertyName = "payment_id")]
    public string PaymentId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the refund
    /// </summary>
    [JsonProperty(PropertyName = "refund_id")]
    public string RefundId { get; set; }

    /// <summary>
    /// Gets or sets the identifier of the charge
    /// </summary>
    [JsonProperty(PropertyName = "charge_id")]
    public string ChargeId { get; set; }

    #endregion
}

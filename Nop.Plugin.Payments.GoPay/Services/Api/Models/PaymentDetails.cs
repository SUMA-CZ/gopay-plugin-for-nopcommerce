using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents an existing payment. The payment secret GoPay sends with it is not read at all
/// </summary>
public class PaymentDetails
{
    #region Properties

    /// <summary>
    /// Gets or sets the identifier of the payment
    /// </summary>
    [JsonProperty(PropertyName = "id")]
    public string Id { get; set; }

    /// <summary>
    /// Gets or sets the order number given when the payment was created
    /// </summary>
    [JsonProperty(PropertyName = "order_number")]
    public string OrderNumber { get; set; }

    /// <summary>
    /// Gets or sets the payment state, as the string GoPay sent; see <see cref="GoPayDefaults.PaymentState"/>
    /// </summary>
    [JsonProperty(PropertyName = "state")]
    public string State { get; set; }

    /// <summary>
    /// Gets or sets the total amount in minor units of the currency
    /// </summary>
    [JsonProperty(PropertyName = "amount")]
    public long Amount { get; set; }

    /// <summary>
    /// Gets or sets the currency code (ISO 4217)
    /// </summary>
    [JsonProperty(PropertyName = "currency")]
    public string Currency { get; set; }

    /// <summary>
    /// Gets or sets the address of the payment on GoPay's gateway
    /// </summary>
    [JsonProperty(PropertyName = "gw_url")]
    public string GatewayUrl { get; set; }

    /// <summary>
    /// Gets or sets the charge of the payment, once an attempt to pay was made
    /// </summary>
    [JsonProperty(PropertyName = "charge")]
    public PaymentCharge Charge { get; set; }

    /// <summary>
    /// Gets or sets GoPay's answer as it was received, without the payment secret
    /// </summary>
    [JsonIgnore]
    public string Json { get; set; }

    #endregion
}

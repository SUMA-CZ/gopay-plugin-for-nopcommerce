using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents a request for a new payment
/// </summary>
public class PaymentCreateRequest
{
    #region Properties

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
    /// Gets or sets the order number of the shop
    /// </summary>
    [JsonProperty(PropertyName = "order_number")]
    public string OrderNumber { get; set; }

    /// <summary>
    /// Gets or sets the order description
    /// </summary>
    [JsonProperty(PropertyName = "order_description")]
    public string OrderDescription { get; set; }

    /// <summary>
    /// Gets or sets the customer
    /// </summary>
    [JsonProperty(PropertyName = "customer")]
    public PaymentCustomer Customer { get; set; }

    /// <summary>
    /// Gets or sets the addresses for the return and for the notification
    /// </summary>
    [JsonProperty(PropertyName = "callback")]
    public PaymentCallback Callback { get; set; }

    #endregion
}

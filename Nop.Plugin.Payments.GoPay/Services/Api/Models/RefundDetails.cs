using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents a refund issued against a payment
/// </summary>
public class RefundDetails
{
    #region Properties

    /// <summary>
    /// Gets or sets the identifier of the refund
    /// </summary>
    [JsonProperty(PropertyName = "id")]
    public string Id { get; set; }

    /// <summary>
    /// Gets or sets the refund state, as the string GoPay sent; see <see cref="GoPayDefaults.RefundState"/>
    /// </summary>
    [JsonProperty(PropertyName = "state")]
    public string State { get; set; }

    /// <summary>
    /// Gets or sets the refunded amount in minor units of the currency
    /// </summary>
    [JsonProperty(PropertyName = "amount")]
    public long Amount { get; set; }

    /// <summary>
    /// Gets or sets the currency code (ISO 4217)
    /// </summary>
    [JsonProperty(PropertyName = "currency")]
    public string Currency { get; set; }

    /// <summary>
    /// Gets or sets the date and time the refund was requested
    /// </summary>
    [JsonProperty(PropertyName = "created_at")]
    public DateTime? CreatedAt { get; set; }

    /// <summary>
    /// Gets or sets the date and time the state of the refund last changed; null until it changes for the first time
    /// </summary>
    [JsonProperty(PropertyName = "updated_at")]
    public DateTime? UpdatedAt { get; set; }

    #endregion
}

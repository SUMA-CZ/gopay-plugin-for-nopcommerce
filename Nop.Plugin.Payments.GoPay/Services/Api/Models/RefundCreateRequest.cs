using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents a request for a refund of a paid payment
/// </summary>
public class RefundCreateRequest
{
    #region Properties

    /// <summary>
    /// Gets or sets the amount to refund in minor units of the currency of the payment
    /// </summary>
    [JsonProperty(PropertyName = "amount")]
    public long Amount { get; set; }

    #endregion
}

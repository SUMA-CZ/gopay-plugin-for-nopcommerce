using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the charge of a payment: an attempt to pay it with a payment instrument
/// </summary>
public class PaymentCharge
{
    #region Properties

    /// <summary>
    /// Gets or sets the identifier of the charge
    /// </summary>
    [JsonProperty(PropertyName = "id")]
    public string Id { get; set; }

    /// <summary>
    /// Gets or sets the state of the charge, as the string GoPay sent (REQUESTED, PROCESSING, ACTION_REQUIRED, SUCCEEDED, FAILED)
    /// </summary>
    [JsonProperty(PropertyName = "state")]
    public string State { get; set; }

    /// <summary>
    /// Gets or sets the payment instrument used
    /// </summary>
    [JsonProperty(PropertyName = "payment_instrument")]
    public PaymentInstrumentData PaymentInstrument { get; set; }

    /// <summary>
    /// Gets or sets the reason of the failure; present only for a failed charge
    /// </summary>
    [JsonProperty(PropertyName = "fail_reason")]
    public string FailReason { get; set; }

    /// <summary>
    /// Gets a value indicating whether the charge failed
    /// </summary>
    [JsonIgnore]
    public bool Failed => string.Equals(State, "FAILED", StringComparison.OrdinalIgnoreCase);

    #endregion
}

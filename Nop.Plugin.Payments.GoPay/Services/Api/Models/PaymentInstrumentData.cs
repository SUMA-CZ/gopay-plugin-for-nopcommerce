using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the payment instrument a charge used
/// </summary>
public class PaymentInstrumentData
{
    #region Properties

    /// <summary>
    /// Gets or sets the kind of the payment instrument, as the string GoPay sent (for example PAYMENT_CARD)
    /// </summary>
    [JsonProperty(PropertyName = "payment_instrument")]
    public string PaymentInstrument { get; set; }

    #endregion
}

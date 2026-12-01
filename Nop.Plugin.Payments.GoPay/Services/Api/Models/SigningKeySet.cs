using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the public keys GoPay signs webhooks with (a JWK Set). Several keys are published while a key is being rotated
/// </summary>
public class SigningKeySet
{
    #region Properties

    /// <summary>
    /// Gets or sets the keys
    /// </summary>
    [JsonProperty(PropertyName = "keys")]
    public List<SigningKey> Keys { get; set; }

    #endregion
}

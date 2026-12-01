using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents a public key GoPay signs webhooks with (a JSON Web Key, RFC 7517)
/// </summary>
public class SigningKey
{
    #region Properties

    /// <summary>
    /// Gets or sets the key type; GoPay uses RSA
    /// </summary>
    [JsonProperty(PropertyName = "kty")]
    public string KeyType { get; set; }

    /// <summary>
    /// Gets or sets the key identifier; matches the "kid" of the protected header of the signature the key verifies
    /// </summary>
    [JsonProperty(PropertyName = "kid")]
    public string KeyId { get; set; }

    /// <summary>
    /// Gets or sets the algorithm; GoPay uses RS256
    /// </summary>
    [JsonProperty(PropertyName = "alg")]
    public string Algorithm { get; set; }

    /// <summary>
    /// Gets or sets the modulus of the RSA public key (base64url)
    /// </summary>
    [JsonProperty(PropertyName = "n")]
    public string Modulus { get; set; }

    /// <summary>
    /// Gets or sets the exponent of the RSA public key (base64url)
    /// </summary>
    [JsonProperty(PropertyName = "e")]
    public string Exponent { get; set; }

    #endregion
}

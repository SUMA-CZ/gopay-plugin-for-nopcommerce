using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the access token and its meta information
/// </summary>
public class AccessToken
{
    #region Properties

    /// <summary>
    /// Gets or sets the token type; always "bearer"
    /// </summary>
    [JsonProperty(PropertyName = "token_type")]
    public string TokenType { get; set; }

    /// <summary>
    /// Gets or sets the access token (a JWT), presented as a Bearer token. It must never be stored, logged or shown
    /// </summary>
    [JsonProperty(PropertyName = "access_token")]
    public string Token { get; set; }

    /// <summary>
    /// Gets or sets the granted scopes (space-separated)
    /// </summary>
    [JsonProperty(PropertyName = "scope")]
    public string Scope { get; set; }

    /// <summary>
    /// Gets or sets the time in seconds after which the token expires
    /// </summary>
    [JsonProperty(PropertyName = "expires_in")]
    public int ExpiresIn { get; set; }

    /// <summary>
    /// Gets or sets the date and time the token was obtained
    /// </summary>
    [JsonIgnore]
    public DateTime ObtainedOnUtc { get; set; }

    /// <summary>
    /// Gets the date and time the token expires
    /// </summary>
    [JsonIgnore]
    public DateTime ExpiresOnUtc => ObtainedOnUtc.AddSeconds(ExpiresIn);

    #endregion
}

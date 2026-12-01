using Newtonsoft.Json;

namespace Nop.Plugin.Payments.GoPay.Services.Api.Models;

/// <summary>
/// Represents the body GoPay sends with every error answer
/// </summary>
public class ErrorResponse
{
    #region Properties

    /// <summary>
    /// Gets or sets the HTTP status code
    /// </summary>
    [JsonProperty(PropertyName = "code")]
    public int Code { get; set; }

    /// <summary>
    /// Gets or sets the error name (for example BAD_REQUEST)
    /// </summary>
    [JsonProperty(PropertyName = "error")]
    public string Error { get; set; }

    /// <summary>
    /// Gets or sets the error message
    /// </summary>
    [JsonProperty(PropertyName = "message")]
    public string Message { get; set; }

    /// <summary>
    /// Gets or sets the detailed error description
    /// </summary>
    [JsonProperty(PropertyName = "detail")]
    public string Detail { get; set; }

    /// <summary>
    /// Gets or sets the request path
    /// </summary>
    [JsonProperty(PropertyName = "path")]
    public string Path { get; set; }

    /// <summary>
    /// Gets or sets the time of the error
    /// </summary>
    [JsonProperty(PropertyName = "timestamp")]
    public string Timestamp { get; set; }

    #endregion
}

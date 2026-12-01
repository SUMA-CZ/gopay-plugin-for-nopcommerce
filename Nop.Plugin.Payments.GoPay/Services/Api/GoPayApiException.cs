namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents a call to GoPay that did not succeed: GoPay answered with an error, did not answer in time,
/// could not be reached, or sent an answer that cannot be read
/// </summary>
public class GoPayApiException : Exception
{
    #region Ctor

    public GoPayApiException(string message, int? statusCode = null, string error = null, string goPayMessage = null, string detail = null,
        Exception innerException = null, string path = null) : base(message, innerException)
    {
        StatusCode = statusCode;
        Error = error;
        GoPayMessage = goPayMessage;
        Detail = detail;
        Path = path;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the HTTP status of GoPay's answer; null when there was no answer
    /// </summary>
    public int? StatusCode { get; }

    /// <summary>
    /// Gets the error name GoPay sent (for example UNAUTHORIZED)
    /// </summary>
    public string Error { get; }

    /// <summary>
    /// Gets the error message GoPay sent
    /// </summary>
    public string GoPayMessage { get; }

    /// <summary>
    /// Gets the error detail GoPay sent
    /// </summary>
    public string Detail { get; }

    /// <summary>
    /// Gets the request path GoPay named in its error answer
    /// </summary>
    public string Path { get; }

    /// <summary>
    /// Gets a value indicating whether GoPay did not answer at all (unreachable or too slow)
    /// </summary>
    public bool NoAnswer => StatusCode is null;

    /// <summary>
    /// Gets a value indicating whether GoPay rejected the credentials (the answer was 401 also after one renewal of the access token)
    /// </summary>
    public bool CredentialsRejected => StatusCode == 401;

    /// <summary>
    /// Gets GoPay's own words, to be put after the plain sentence wherever the merchant is told about the failure:
    /// the HTTP status, the error name, the message and the detail; or the reason why there was no answer
    /// </summary>
    public string GoPayDetails => NoAnswer
        ? Message
        : string.Join(", ", new[] { $"HTTP {StatusCode}", Error, GoPayMessage, Detail }.Where(value => !string.IsNullOrWhiteSpace(value)));

    #endregion
}

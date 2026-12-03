namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the result of checking credentials with GoPay
/// </summary>
public class GoPayCredentialsCheckResult
{
    /// <summary>
    /// Gets or sets a value indicating whether GoPay accepted the credentials: the Client ID with the Client Secret,
    /// and the GoID with them when GoPay could be asked about it
    /// </summary>
    public bool Accepted { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether GoPay was asked about the GoID and gave a verdict.
    /// It is not asked when the scope to read events is not granted
    /// </summary>
    public bool GoIdChecked { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether GoPay accepted the Client ID and the Client Secret and refused them for the GoID;
    /// <see cref="Error"/> then carries GoPay's answer about the GoID
    /// </summary>
    public bool GoIdRejected { get; set; }

    /// <summary>
    /// Gets or sets the scopes GoPay granted (space-separated)
    /// </summary>
    public string GrantedScopes { get; set; }

    /// <summary>
    /// Gets or sets the scopes of <see cref="GoPayDefaults.Scopes"/> that GoPay did not grant
    /// </summary>
    public IList<string> MissingScopes { get; set; } = new List<string>();

    /// <summary>
    /// Gets or sets the failure, when the credentials were not accepted; it carries GoPay's own answer
    /// </summary>
    public GoPayApiException Error { get; set; }

    /// <summary>
    /// Gets a value indicating whether GoPay refused the credentials: the Client ID and the Client Secret (401), the request for access
    /// (400, 403) or the GoID (400, 403, 404). No answer, an error on GoPay's side, too many requests and an answer that cannot
    /// be read say nothing about the credentials
    /// </summary>
    public bool Refused => Error?.StatusCode is 400 or 401 or 403 or 404;
}

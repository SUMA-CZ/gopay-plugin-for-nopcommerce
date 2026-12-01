namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the result of checking credentials with GoPay
/// </summary>
public class GoPayCredentialsCheckResult
{
    /// <summary>
    /// Gets or sets a value indicating whether GoPay accepted the credentials
    /// </summary>
    public bool Accepted { get; set; }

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
}

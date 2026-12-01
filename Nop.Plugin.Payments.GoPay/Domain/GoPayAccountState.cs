using Nop.Core;

namespace Nop.Plugin.Payments.GoPay.Domain;

/// <summary>
/// Represents what the plugin knows about one GoPay account: an environment together with a GoID.
/// No secret and no access token is stored here
/// </summary>
public class GoPayAccountState : BaseEntity
{
    /// <summary>
    /// Gets or sets the key of the account (unique), see <see cref="Services.Api.GoPayCredentials.GetAccountKey"/>
    /// </summary>
    public string AccountKey { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether it is an account of the production environment; otherwise of the test environment
    /// </summary>
    public bool IsProduction { get; set; }

    /// <summary>
    /// Gets or sets the GoID
    /// </summary>
    public string GoId { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether GoPay accepted the credentials when they were last checked
    /// </summary>
    public bool CredentialsAccepted { get; set; }

    /// <summary>
    /// Gets or sets the date and time the credentials were last checked
    /// </summary>
    public DateTime? CredentialsCheckedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets GoPay's own answer to the last check of the credentials, when they were rejected
    /// </summary>
    public string CredentialsError { get; set; }

    /// <summary>
    /// Gets or sets the scopes GoPay granted (space-separated)
    /// </summary>
    public string GrantedScopes { get; set; }

    /// <summary>
    /// Gets or sets the date and time the last access token was obtained
    /// </summary>
    public DateTime? TokenObtainedOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the last access token expires
    /// </summary>
    public DateTime? TokenExpiresOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the event log cursor: the time of the newest event of the last complete read
    /// </summary>
    public DateTime? EventLogCursorUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event log was last read, successfully or not
    /// </summary>
    public DateTime? EventLogReadOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the event log was last read successfully
    /// </summary>
    public DateTime? EventLogSucceededOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the result of the last read of the event log: empty when it succeeded, otherwise what failed, with GoPay's own answer
    /// </summary>
    public string EventLogError { get; set; }

    /// <summary>
    /// Gets or sets the number of events processed so far
    /// </summary>
    public int EventsProcessed { get; set; }

    /// <summary>
    /// Gets or sets the date and time the last notification arrived
    /// </summary>
    public DateTime? LastNotificationOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the last webhook arrived
    /// </summary>
    public DateTime? LastWebhookOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the date and time the last webhook was refused
    /// </summary>
    public DateTime? LastRefusedWebhookOnUtc { get; set; }

    /// <summary>
    /// Gets or sets the reason the last refused webhook was refused for
    /// </summary>
    public string LastRefusedWebhookReason { get; set; }

    /// <summary>
    /// Gets or sets the number of payments that could not be created since <see cref="CreateFailuresSinceUtc"/>
    /// </summary>
    public int CreateFailureCount { get; set; }

    /// <summary>
    /// Gets or sets the date and time the failed payment creations are counted from
    /// </summary>
    public DateTime? CreateFailuresSinceUtc { get; set; }
}

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the recorder of the exchanges with GoPay. The GoPay client reports every request and its answer here;
/// the notification and webhook endpoints report what they received.
/// An implementation never throws: a failure to record must not affect a payment
/// </summary>
public interface IGoPayExchangeRecorder
{
    /// <summary>
    /// Record an exchange. The implementation passes the content and the error through <see cref="GoPayRedactor.Redact"/>
    /// and keeps the content only when <see cref="GoPayExchangeRecord.RecordContent"/> is set
    /// </summary>
    /// <param name="record">
    /// Exchange. The GoPay client hands over what it sent and received already redacted (redacting again changes nothing)
    /// and without the content when it is not to be kept; the endpoints hand over what they received as it came
    /// </param>
    /// <returns>A task that represents the asynchronous operation</returns>
    Task RecordAsync(GoPayExchangeRecord record);

    /// <summary>
    /// Record that an access token was obtained. The token itself is never passed here
    /// </summary>
    /// <param name="credentials">Credentials the token was obtained with</param>
    /// <param name="grantedScopes">Scopes GoPay granted (space-separated)</param>
    /// <param name="obtainedOnUtc">Date and time the token was obtained</param>
    /// <param name="expiresOnUtc">Date and time the token expires</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    Task RecordTokenAsync(GoPayCredentials credentials, string grantedScopes, DateTime obtainedOnUtc, DateTime expiresOnUtc);
}

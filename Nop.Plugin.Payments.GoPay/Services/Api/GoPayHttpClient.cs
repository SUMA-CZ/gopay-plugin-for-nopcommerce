using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the HTTP client to request the GoPay Payments API v4.
/// It takes the credentials with each call, so one client serves any store and both environments.
/// Every method throws <see cref="GoPayApiException"/> when the call did not succeed, unless stated otherwise
/// </summary>
public class GoPayHttpClient
{
    #region Fields

    private readonly GoPayTokenCache _tokenCache;
    private readonly HttpClient _httpClient;
    private readonly IGoPayExchangeRecorder _exchangeRecorder;

    #endregion

    #region Ctor

    public GoPayHttpClient(GoPayTokenCache tokenCache,
        HttpClient httpClient,
        IGoPayExchangeRecorder exchangeRecorder)
    {
        _tokenCache = tokenCache;
        _httpClient = httpClient;
        _exchangeRecorder = exchangeRecorder;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get an access token with all the scopes of <see cref="GoPayDefaults.Scopes"/>.
    /// A held token is reused until shortly before it expires
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="forceNew">Whether to request a new token from GoPay even when a valid one is held</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the access token
    /// </returns>
    public virtual Task<AccessToken> GetAccessTokenAsync(GoPayCredentials credentials, bool forceNew = false)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Check the credentials with GoPay by requesting a new access token. This method does not throw
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result of the check
    /// </returns>
    public virtual Task<GoPayCredentialsCheckResult> CheckCredentialsAsync(GoPayCredentials credentials)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Create a payment
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="request">Payment to create</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the new payment
    /// </returns>
    public virtual Task<PaymentDetails> CreatePaymentAsync(GoPayCredentials credentials, PaymentCreateRequest request, int? orderId = null)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get the current state of a payment
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="paymentId">GoPay payment identifier</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the payment
    /// </returns>
    public virtual Task<PaymentDetails> GetPaymentAsync(GoPayCredentials credentials, string paymentId, int? orderId = null)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Cancel a payment nobody tried to pay yet. GoPay refuses it (409) for a payment in any state other than CREATED
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="paymentId">GoPay payment identifier</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task CancelPaymentAsync(GoPayCredentials credentials, string paymentId, int? orderId = null)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Get the events of the GoID that occurred at or after the passed time. All pages are read (next_page_url is followed to the end);
    /// when any page fails the method throws and returns nothing
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="occurredAfterUtc">Time the events are read from</param>
    /// <param name="types">Event types to read (comma-separated); null to use <see cref="GoPayDefaults.EventTypes"/></param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the events, newest first
    /// </returns>
    public virtual Task<IList<EventDetails>> GetEventsAsync(GoPayCredentials credentials, DateTime occurredAfterUtc, string types = null)
    {
        throw new NotImplementedException();
    }

    #endregion
}

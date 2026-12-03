using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Net.Http.Headers;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the HTTP client to request the GoPay Payments API v4.
/// It takes the credentials with each call, so one client serves any store and both environments.
/// Every method throws <see cref="GoPayApiException"/> when the call did not succeed, unless stated otherwise
/// </summary>
public class GoPayHttpClient
{
    #region Constants

    /// <summary>
    /// The scope the event log is read with
    /// </summary>
    private const string EVENT_SCOPE = "event:read";

    private const string FORM_CONTENT_TYPE = "application/x-www-form-urlencoded";
    private const string PAYMENT_SECRET = "payment_secret";

    #endregion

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

    #region Utilities

    /// <summary>
    /// Check that the credentials can be used at all
    /// </summary>
    /// <param name="credentials">Credentials</param>
    private static void EnsureComplete(GoPayCredentials credentials)
    {
        if (credentials is null ||
            string.IsNullOrWhiteSpace(credentials.GoId) ||
            string.IsNullOrWhiteSpace(credentials.ClientId) ||
            string.IsNullOrWhiteSpace(credentials.ClientSecret))
        {
            throw new GoPayApiException("GoPay was not asked: the GoID, the Client ID or the Client Secret is missing");
        }
    }

    /// <summary>
    /// Get the address of an operation
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="path">Path of the operation below the address of the API, with the query string</param>
    /// <returns>Address</returns>
    private static Uri GetUri(GoPayCredentials credentials, string path)
    {
        return new Uri(new Uri(credentials.ServiceUrl), path);
    }

    /// <summary>
    /// Get the path of a request the way GoPay writes it in its own answers: below the address of the API, with the query string
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="uri">Address of the request</param>
    /// <returns>Path</returns>
    private static string GetPath(GoPayCredentials credentials, Uri uri)
    {
        var address = uri.AbsoluteUri;
        var serviceUrl = credentials.ServiceUrl;

        return address.StartsWith(serviceUrl, StringComparison.OrdinalIgnoreCase)
            ? $"/{address[serviceUrl.Length..]}"
            : uri.PathAndQuery;
    }

    /// <summary>
    /// Check whether GoPay refused a request for an access token for a reason other than the Client ID and the Client Secret
    /// (which it answers with 401). GoPay does not document its answer to a scope that is not granted
    /// </summary>
    /// <param name="exception">Failure</param>
    /// <returns>Whether the answer was 400 or 403</returns>
    private static bool IsRefusal(GoPayApiException exception)
    {
        return exception.StatusCode is (int)HttpStatusCode.BadRequest or (int)HttpStatusCode.Forbidden;
    }

    /// <summary>
    /// Check whether GoPay refused the call that asks about the GoID because of the GoID. The sandbox answers 404
    /// ("Eshop not found") to a GoID the credentials do not belong to and 400 to one that is not a number; the call carries
    /// nothing else GoPay could refuse. 403 is not recorded: it is what the documentation gives for an operation that is not allowed
    /// </summary>
    /// <param name="exception">Failure</param>
    /// <returns>Whether the answer was 400, 403 or 404</returns>
    private static bool IsGoIdRefusal(GoPayApiException exception)
    {
        return exception.StatusCode is (int)HttpStatusCode.BadRequest or (int)HttpStatusCode.Forbidden or (int)HttpStatusCode.NotFound;
    }

    /// <summary>
    /// Split a list of scopes
    /// </summary>
    /// <param name="scopes">Scopes (space-separated)</param>
    /// <returns>Scopes</returns>
    private static List<string> SplitScopes(string scopes)
    {
        return (scopes ?? string.Empty)
            .Split([' ', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Write down the headers and the content of a request or of an answer
    /// </summary>
    /// <param name="firstLine">First line</param>
    /// <param name="content">Content</param>
    /// <param name="headers">Headers of the message and of its content</param>
    /// <returns>Text</returns>
    private static string Describe(string firstLine, string content, params HttpHeaders[] headers)
    {
        //the headers are written as they are sent, without being parsed
        var builder = new StringBuilder(firstLine);
        foreach (var header in headers.Where(collection => collection is not null).SelectMany(collection => collection.NonValidated))
            builder.Append('\n').Append(header.Key).Append(": ").Append(header.Value.ToString());

        if (!string.IsNullOrEmpty(content))
            builder.Append("\n\n").Append(content);

        return builder.ToString();
    }

    /// <summary>
    /// Read the claims of a JWT. The signature is not checked: the token came from GoPay over HTTPS a moment ago
    /// </summary>
    /// <param name="jwt">JWT</param>
    /// <returns>Claims; null when the text is not a JWT</returns>
    private static JObject ReadJwtClaims(string jwt)
    {
        var parts = jwt?.Split('.');
        if (parts is null || parts.Length < 2)
            return null;

        try
        {
            var payload = parts[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');

            return GoPayJson.TryParse(Encoding.UTF8.GetString(Convert.FromBase64String(payload)), out var claims)
                ? claims as JObject
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>
    /// Fill in what the answer with the access token left out from the claims of the token itself (GoPay documents both as readable)
    /// </summary>
    /// <param name="accessToken">Access token</param>
    private static void CompleteFromClaims(AccessToken accessToken)
    {
        if (accessToken.ExpiresIn > 0 && !string.IsNullOrWhiteSpace(accessToken.Scope))
            return;

        var claims = ReadJwtClaims(accessToken.Token);
        if (claims is null)
            return;

        if (accessToken.ExpiresIn <= 0 &&
            long.TryParse(GoPayJson.GetString(claims, "exp"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expiration))
        {
            var seconds = (DateTimeOffset.FromUnixTimeSeconds(expiration).UtcDateTime - accessToken.ObtainedOnUtc).TotalSeconds;
            accessToken.ExpiresIn = (int)Math.Clamp(seconds, 0, int.MaxValue);
        }

        if (string.IsNullOrWhiteSpace(accessToken.Scope))
        {
            accessToken.Scope = claims["scope"] switch
            {
                JArray scopes => string.Join(' ', scopes.OfType<JValue>().Select(scope => scope.Value?.ToString())),
                _ => GoPayJson.GetString(claims, "scope")
            };
        }
    }

    /// <summary>
    /// Get the exception to keep as the cause of a failure. The text of an exception ends up in logs,
    /// so one that names a secret is not kept
    /// </summary>
    /// <param name="exception">Exception</param>
    /// <returns>The exception; null when its text holds a secret</returns>
    private static Exception GetSafeInnerException(Exception exception)
    {
        var text = exception?.ToString();

        return text == GoPayRedactor.RemoveSecrets(text) ? exception : null;
    }

    /// <summary>
    /// Create the exception for an answer of GoPay that reports an error
    /// </summary>
    /// <param name="response">Answer</param>
    /// <returns>Exception</returns>
    private static GoPayApiException CreateException(GoPayResponse response)
    {
        ErrorResponse error = null;
        try
        {
            //an error answer need not be JSON at all (a proxy in between, for example)
            if (GoPayJson.TryParse(response.Content, out var token) && token is JObject)
                error = GoPayJson.ToObject<ErrorResponse>(token, true);
        }
        catch (Exception)
        {
            error = null;
        }

        var name = GoPayRedactor.RemoveSecrets(error?.Error);
        var goPayMessage = GoPayRedactor.RemoveSecrets(error?.Message);
        var detail = GoPayRedactor.RemoveSecrets(error?.Detail);
        var words = string.Join(", ", new[] { name, goPayMessage, detail }.Where(value => !string.IsNullOrWhiteSpace(value)));
        var message = $"GoPay answered HTTP {response.StatusCode} to {response.Method} {response.Path}";

        return new GoPayApiException(string.IsNullOrEmpty(words) ? message : $"{message}: {words}",
            response.StatusCode, name, goPayMessage, detail, path: GoPayRedactor.RemoveSecrets(error?.Path));
    }

    /// <summary>
    /// Create the exception for an answer of GoPay that reports success and cannot be read
    /// </summary>
    /// <param name="response">Answer</param>
    /// <param name="reason">What is wrong with the answer</param>
    /// <param name="innerException">Exception the reading ended with</param>
    /// <returns>Exception</returns>
    private static GoPayApiException CreateUnreadableException(GoPayResponse response, string reason, Exception innerException = null)
    {
        return new GoPayApiException(
            $"GoPay's answer to {response.Method} {response.Path} (HTTP {response.StatusCode}) could not be read: {GoPayRedactor.RemoveSecrets(reason)}",
            response.StatusCode, innerException: GetSafeInnerException(innerException));
    }

    /// <summary>
    /// Read an object from an answer of GoPay
    /// </summary>
    /// <typeparam name="T">Type of the object</typeparam>
    /// <param name="response">Answer</param>
    /// <param name="prepare">What to do with the JSON before the object is read from it</param>
    /// <returns>The object and the JSON it was read from</returns>
    private static (T Value, JObject Json) Read<T>(GoPayResponse response, Action<JObject> prepare = null) where T : class
    {
        if (!GoPayJson.TryParse(response.Content, out var token) || token is not JObject json)
            throw CreateUnreadableException(response, "it is not a JSON object");

        prepare?.Invoke(json);

        try
        {
            var value = GoPayJson.ToObject<T>(json) ?? throw CreateUnreadableException(response, "it is empty");

            return (value, json);
        }
        catch (Exception exception) when (exception is not GoPayApiException)
        {
            throw CreateUnreadableException(response, exception.Message, exception);
        }
    }

    /// <summary>
    /// Read a payment from an answer of GoPay. The payment secret is dropped here and goes no further
    /// </summary>
    /// <param name="response">Answer</param>
    /// <returns>Payment</returns>
    private static PaymentDetails ReadPayment(GoPayResponse response)
    {
        var (payment, json) = Read<PaymentDetails>(response, answer =>
        {
            var secrets = answer.Descendants().OfType<JProperty>()
                .Where(property => property.Name.Equals(PAYMENT_SECRET, StringComparison.OrdinalIgnoreCase))
                .ToList();
            foreach (var secret in secrets)
                secret.Remove();
        });

        if (string.IsNullOrWhiteSpace(payment.Id))
            throw CreateUnreadableException(response, "it has no payment identifier");

        payment.Json = json.ToString(Formatting.None);

        return payment;
    }

    /// <summary>
    /// Get the address of the next page of the event log
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="response">Answer with the current page</param>
    /// <param name="currentUri">Address of the current page</param>
    /// <param name="nextPageUrl">Address of the next page as GoPay sent it</param>
    /// <returns>Address; null when the current page is the last one</returns>
    private static Uri GetNextPageUri(GoPayCredentials credentials, GoPayResponse response, Uri currentUri, string nextPageUrl)
    {
        if (string.IsNullOrWhiteSpace(nextPageUrl))
            return null;

        if (!Uri.TryCreate(currentUri, nextPageUrl.Trim(), out var nextUri))
            throw CreateUnreadableException(response, "the address of the next page is not an address");

        //the access token goes to GoPay only, whatever the answer says
        if (Uri.Compare(nextUri, new Uri(credentials.ServiceUrl), UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) != 0)
            throw CreateUnreadableException(response, $"the next page is not at GoPay's address ({nextUri.GetLeftPart(UriPartial.Authority)})");

        return nextUri;
    }

    /// <summary>
    /// Hand an exchange to the recorder. A failure to record never affects the call
    /// </summary>
    /// <param name="record">Exchange</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task RecordAsync(GoPayExchangeRecord record)
    {
        try
        {
            await _exchangeRecorder.RecordAsync(record);
        }
        catch
        {
            //ignore
        }
    }

    /// <summary>
    /// Send a request to GoPay and report the exchange to the recorder; secrets are removed before anything is reported
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="method">HTTP method</param>
    /// <param name="uri">Address</param>
    /// <param name="authorization">Value of the Authorization header</param>
    /// <param name="content">Content of the request; null for none</param>
    /// <param name="contentType">Media type of the content</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <param name="paymentId">GoPay payment identifier, for the exchange log</param>
    /// <param name="paymentIdFromAnswer">Whether the payment identifier is to be taken from the answer (a new payment)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the answer, whatever its status
    /// </returns>
    private async Task<GoPayResponse> SendAsync(GoPayCredentials credentials, HttpMethod method, Uri uri, string authorization,
        string content = null, string contentType = null, int? orderId = null, string paymentId = null, bool paymentIdFromAnswer = false)
    {
        var path = GetPath(credentials, uri);
        var record = new GoPayExchangeRecord
        {
            CreatedOnUtc = UtcNow,
            Direction = GoPayExchangeDirection.Request,
            IsProduction = credentials.IsProduction,
            GoId = credentials.GoId?.Trim(),
            Method = method.Method,
            Path = path,
            OrderId = orderId,
            GoPayPaymentId = paymentId,
            RecordContent = credentials.RecordContent
        };

        using var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation(HeaderNames.Authorization, authorization);
        request.Headers.TryAddWithoutValidation(HeaderNames.UserAgent, GoPayDefaults.UserAgent);
        request.Headers.TryAddWithoutValidation(HeaderNames.Accept, MimeTypes.ApplicationJson);
        if (content is not null)
            request.Content = new StringContent(content, Encoding.UTF8, contentType);

        if (credentials.RecordContent)
            record.RequestContent = GoPayRedactor.Redact(Describe($"{method.Method} {uri.AbsoluteUri}", content, request.Headers, request.Content?.Headers));

        GoPayResponse response = null;
        GoPayApiException failure = null;
        var timeout = RequestTimeout;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            using var cancellation = new CancellationTokenSource(timeout);
            using var httpResponse = await _httpClient.SendAsync(request, cancellation.Token);
            var responseContent = httpResponse.Content is null ? null : await httpResponse.Content.ReadAsStringAsync(cancellation.Token);
            response = new GoPayResponse((int)httpResponse.StatusCode, httpResponse.IsSuccessStatusCode, responseContent, method.Method, path);

            if (credentials.RecordContent)
            {
                record.ResponseContent = GoPayRedactor.Redact(Describe($"HTTP {response.StatusCode} {httpResponse.ReasonPhrase}".TrimEnd(),
                    responseContent, httpResponse.Headers, httpResponse.Content?.Headers));
            }
        }
        catch (OperationCanceledException exception)
        {
            failure = new GoPayApiException(
                $"GoPay did not answer {method.Method} {path} within {timeout.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture)} seconds",
                innerException: GetSafeInnerException(exception));
        }
        catch (HttpRequestException exception)
        {
            failure = new GoPayApiException($"GoPay could not be reached for {method.Method} {path}: {GoPayRedactor.RemoveSecrets(exception.Message)}",
                innerException: GetSafeInnerException(exception));
        }
        catch (Exception exception)
        {
            failure = new GoPayApiException($"The request {method.Method} {path} to GoPay failed: {GoPayRedactor.RemoveSecrets(exception.Message)}",
                innerException: GetSafeInnerException(exception));
        }

        record.DurationMilliseconds = (int)Math.Min(stopwatch.ElapsedMilliseconds, int.MaxValue);
        record.StatusCode = response?.StatusCode;
        if (failure is not null)
            record.Error = failure.Message;
        else if (!response.IsSuccess)
            record.Error = GoPayRedactor.Redact(string.IsNullOrWhiteSpace(response.Content) ? $"HTTP {response.StatusCode}" : response.Content);
        else if (paymentIdFromAnswer && GoPayJson.TryParse(response.Content, out var answer))
            record.GoPayPaymentId = GoPayJson.GetString(answer, "id");

        await RecordAsync(record);

        return failure is null ? response : throw failure;
    }

    /// <summary>
    /// Send a request that needs an access token. When GoPay answers 401 the access token is renewed and the request repeated, once
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="method">HTTP method</param>
    /// <param name="uri">Address</param>
    /// <param name="content">JSON content of the request; null for none</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <param name="paymentId">GoPay payment identifier, for the exchange log</param>
    /// <param name="paymentIdFromAnswer">Whether the payment identifier is to be taken from the answer (a new payment)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the answer; its status reports success
    /// </returns>
    private async Task<GoPayResponse> SendAuthorizedAsync(GoPayCredentials credentials, HttpMethod method, Uri uri,
        string content = null, int? orderId = null, string paymentId = null, bool paymentIdFromAnswer = false)
    {
        var accessToken = await ObtainAccessTokenAsync(credentials, false);
        var response = await SendAsync(credentials, method, uri, $"Bearer {accessToken.Token}",
            content, MimeTypes.ApplicationJson, orderId, paymentId, paymentIdFromAnswer);

        if (response.StatusCode == (int)HttpStatusCode.Unauthorized)
        {
            //GoPay no longer accepts the token (a 401 means the request was not carried out): get a new one and repeat, once
            accessToken = await ObtainAccessTokenAsync(credentials, true, accessToken);
            response = await SendAsync(credentials, method, uri, $"Bearer {accessToken.Token}",
                content, MimeTypes.ApplicationJson, orderId, paymentId, paymentIdFromAnswer);
        }

        return response.IsSuccess ? response : throw CreateException(response);
    }

    /// <summary>
    /// Request a new access token from GoPay
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="scopes">Scopes to ask for (space-separated)</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the access token
    /// </returns>
    private async Task<AccessToken> RequestAccessTokenAsync(GoPayCredentials credentials, string scopes)
    {
        var obtainedOnUtc = UtcNow;
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{credentials.ClientId.Trim()}:{credentials.ClientSecret.Trim()}"));
        var response = await SendAsync(credentials, HttpMethod.Post, GetUri(credentials, "oauth2/token"), $"Basic {basic}",
            $"grant_type=client_credentials&scope={Uri.EscapeDataString(scopes)}", FORM_CONTENT_TYPE);
        if (!response.IsSuccess)
            throw CreateException(response);

        //the reason is fixed text: what Newtonsoft says about a failure could quote the token
        AccessToken accessToken;
        try
        {
            accessToken = Read<AccessToken>(response).Value;
        }
        catch (GoPayApiException)
        {
            throw CreateUnreadableException(response, "it is not an access token");
        }

        if (string.IsNullOrWhiteSpace(accessToken.Token))
            throw CreateUnreadableException(response, "it has no access token");

        accessToken.ObtainedOnUtc = obtainedOnUtc;
        CompleteFromClaims(accessToken);

        return accessToken;
    }

    /// <summary>
    /// Request a new access token with all the scopes, or with those of them GoPay grants. GoPay does not document what it does with
    /// a scope that is not granted: it can leave it out, or refuse the request. After a refusal each scope is asked for on its own,
    /// and those that are granted are asked for together; they are kept, so that they are looked for once
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the access token
    /// </returns>
    private async Task<AccessToken> RequestAccessTokenAsync(GoPayCredentials credentials)
    {
        var requestedScopes = SplitScopes(Scopes);
        try
        {
            return await RequestAccessTokenAsync(credentials, _tokenCache.GetScopes(credentials) ?? Scopes);
        }
        catch (GoPayApiException exception) when (IsRefusal(exception) && requestedScopes.Count > 1)
        {
            var grantedScopes = new List<string>();
            foreach (var scope in requestedScopes)
            {
                try
                {
                    var scopeToken = await RequestAccessTokenAsync(credentials, scope);
                    if (string.IsNullOrWhiteSpace(scopeToken.Scope) || SplitScopes(scopeToken.Scope).Contains(scope, StringComparer.Ordinal))
                        grantedScopes.Add(scope);
                }
                catch (GoPayApiException scopeException) when (IsRefusal(scopeException))
                {
                    //this scope is not granted
                }
            }

            //no scope on its own either: the request is refused for another reason, which GoPay's first answer states
            if (grantedScopes.Count == 0)
                throw;

            var scopes = string.Join(' ', grantedScopes);
            var accessToken = await RequestAccessTokenAsync(credentials, scopes);
            if (string.IsNullOrWhiteSpace(accessToken.Scope))
                accessToken.Scope = scopes;

            _tokenCache.SetScopes(credentials, scopes);

            return accessToken;
        }
    }

    /// <summary>
    /// Check the GoID with GoPay: the request for an access token does not carry it, so GoPay accepts the Client ID and
    /// the Client Secret whatever the GoID is. The newest event of the GoID is asked for, the cheapest call that names the GoID
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="accessToken">Access token with the scope to read events</param>
    /// <param name="result">Result of the check of the credentials, to complete</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task CheckGoIdAsync(GoPayCredentials credentials, AccessToken accessToken, GoPayCredentialsCheckResult result)
    {
        var uri = GetUri(credentials, $"eshops/{Uri.EscapeDataString(credentials.GoId.Trim())}/events?max_items=1");
        var response = await SendAsync(credentials, HttpMethod.Get, uri, $"Bearer {accessToken.Token}");
        if (response.IsSuccess)
        {
            result.GoIdChecked = true;

            return;
        }

        //GoPay knows the Client ID and the Client Secret and refuses them for this GoID
        var exception = CreateException(response);
        result.Accepted = false;
        result.Error = exception;
        result.GoIdChecked = IsGoIdRefusal(exception);
        result.GoIdRejected = result.GoIdChecked;
    }

    /// <summary>
    /// Get an access token; a held one when it is still good
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="forceNew">Whether to request a new token from GoPay even when a valid one is held</param>
    /// <param name="rejectedToken">The token GoPay has just refused; a newer one obtained meanwhile by another caller is used instead of a further request</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the access token
    /// </returns>
    private async Task<AccessToken> ObtainAccessTokenAsync(GoPayCredentials credentials, bool forceNew, AccessToken rejectedToken = null)
    {
        EnsureComplete(credentials);

        var held = _tokenCache.Get(credentials);
        if (!forceNew && IsUsable(held))
            return held;

        //callers that need a token at the same moment make one request; nobody waits longer than one request may take
        using var tokenLock = await _tokenCache.LockAsync(credentials, RequestTimeout);

        held = _tokenCache.Get(credentials);
        if (IsUsable(held) && (!forceNew || (rejectedToken is not null && held.Token != rejectedToken.Token)))
            return held;

        AccessToken accessToken;
        try
        {
            accessToken = await RequestAccessTokenAsync(credentials);
        }
        catch (GoPayApiException exception) when (exception.CredentialsRejected)
        {
            _tokenCache.Remove(credentials);
            throw;
        }

        _tokenCache.Set(credentials, accessToken);

        try
        {
            await _exchangeRecorder.RecordTokenAsync(credentials, accessToken.Scope, accessToken.ObtainedOnUtc, accessToken.ExpiresOnUtc);
        }
        catch
        {
            //ignore
        }

        return accessToken;
    }

    /// <summary>
    /// Check whether an access token can still be used
    /// </summary>
    /// <param name="accessToken">Access token</param>
    /// <returns>Whether there is a token and the time left to its expiration is longer than <see cref="GoPayDefaults.TokenRenewalMargin"/></returns>
    private bool IsUsable(AccessToken accessToken)
    {
        return !string.IsNullOrWhiteSpace(accessToken?.Token) && accessToken.ExpiresOnUtc - GoPayDefaults.TokenRenewalMargin > UtcNow;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get an access token with the scopes of <see cref="GoPayDefaults.Scopes"/> that GoPay grants.
    /// A held token is reused until shortly before it expires
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="forceNew">Whether to request a new token from GoPay even when a valid one is held</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the access token
    /// </returns>
    public virtual async Task<AccessToken> GetAccessTokenAsync(GoPayCredentials credentials, bool forceNew = false)
    {
        return await ObtainAccessTokenAsync(credentials, forceNew);
    }

    /// <summary>
    /// Check the credentials with GoPay by requesting a new access token and, because that request does not carry the GoID,
    /// by asking for the newest event of the GoID. This method does not throw.
    /// All the scopes are asked for, also when GoPay refused that before: what is missing can have been granted since
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the result of the check
    /// </returns>
    public virtual async Task<GoPayCredentialsCheckResult> CheckCredentialsAsync(GoPayCredentials credentials)
    {
        var result = new GoPayCredentialsCheckResult();
        try
        {
            EnsureComplete(credentials);
            _tokenCache.SetScopes(credentials, null);

            var accessToken = await ObtainAccessTokenAsync(credentials, true);
            result.Accepted = true;
            result.GrantedScopes = accessToken.Scope;

            //when GoPay does not say what it granted, nothing is reported as missing
            if (!string.IsNullOrWhiteSpace(accessToken.Scope))
                result.MissingScopes = SplitScopes(Scopes).Except(SplitScopes(accessToken.Scope), StringComparer.Ordinal).ToList();

            //without the scope to read events there is no call that names the GoID and changes nothing
            if (!result.MissingScopes.Contains(GoPayDefaults.Scope.EVENT_READ, StringComparer.Ordinal))
                await CheckGoIdAsync(credentials, accessToken, result);
        }
        catch (GoPayApiException exception)
        {
            //also when GoPay accepted the Client ID and the Client Secret and could not be asked about the GoID: the check did not finish
            result.Accepted = false;
            result.Error = exception;
        }
        catch (Exception exception)
        {
            result.Accepted = false;
            result.Error = new GoPayApiException($"The credentials could not be checked: {GoPayRedactor.RemoveSecrets(exception.Message)}",
                innerException: GetSafeInnerException(exception));
        }

        return result;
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
    public virtual async Task<PaymentDetails> CreatePaymentAsync(GoPayCredentials credentials, PaymentCreateRequest request, int? orderId = null)
    {
        EnsureComplete(credentials);
        if (request is null)
            throw new GoPayApiException("GoPay was not asked: there is no payment to create");

        var uri = GetUri(credentials, $"eshops/{Uri.EscapeDataString(credentials.GoId.Trim())}/payments");
        var response = await SendAuthorizedAsync(credentials, HttpMethod.Post, uri, GoPayJson.Serialize(request), orderId, paymentIdFromAnswer: true);

        return ReadPayment(response);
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
    public virtual async Task<PaymentDetails> GetPaymentAsync(GoPayCredentials credentials, string paymentId, int? orderId = null)
    {
        EnsureComplete(credentials);
        if (string.IsNullOrWhiteSpace(paymentId))
            throw new GoPayApiException("GoPay was not asked: there is no payment identifier");

        var uri = GetUri(credentials, $"payments/{Uri.EscapeDataString(paymentId.Trim())}");
        var response = await SendAuthorizedAsync(credentials, HttpMethod.Get, uri, orderId: orderId, paymentId: paymentId.Trim());

        return ReadPayment(response);
    }

    /// <summary>
    /// Cancel a payment nobody tried to pay yet. GoPay refuses it (409) for a payment in any state other than CREATED
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="paymentId">GoPay payment identifier</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task CancelPaymentAsync(GoPayCredentials credentials, string paymentId, int? orderId = null)
    {
        EnsureComplete(credentials);
        if (string.IsNullOrWhiteSpace(paymentId))
            throw new GoPayApiException("GoPay was not asked: there is no payment identifier");

        var uri = GetUri(credentials, $"payments/{Uri.EscapeDataString(paymentId.Trim())}");
        await SendAuthorizedAsync(credentials, HttpMethod.Delete, uri, orderId: orderId, paymentId: paymentId.Trim());
    }

    /// <summary>
    /// Request a refund of a paid payment. GoPay only accepts the request (201); the refund is settled later.
    /// GoPay refuses it (409) for a payment that is neither PAID nor PARTIALLY_REFUNDED, for an amount over what is left
    /// of the payment, and for a part of a card payment the card company has not processed yet
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="paymentId">GoPay payment identifier</param>
    /// <param name="amountInMinorUnits">Amount to refund in minor units of the currency of the payment</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the new refund
    /// </returns>
    public virtual async Task<RefundDetails> CreateRefundAsync(GoPayCredentials credentials, string paymentId, long amountInMinorUnits, int? orderId = null)
    {
        EnsureComplete(credentials);
        if (string.IsNullOrWhiteSpace(paymentId))
            throw new GoPayApiException("GoPay was not asked: there is no payment identifier");
        if (amountInMinorUnits <= 0)
            throw new GoPayApiException("GoPay was not asked: there is no amount to refund");

        var uri = GetUri(credentials, $"payments/{Uri.EscapeDataString(paymentId.Trim())}/refunds");
        var response = await SendAuthorizedAsync(credentials, HttpMethod.Post, uri,
            GoPayJson.Serialize(new RefundCreateRequest { Amount = amountInMinorUnits }), orderId, paymentId.Trim());

        var refund = Read<RefundDetails>(response).Value;
        if (string.IsNullOrWhiteSpace(refund.Id))
            throw CreateUnreadableException(response, "it has no refund identifier");

        return refund;
    }

    /// <summary>
    /// Get every refund issued against a payment, whoever issued it
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="paymentId">GoPay payment identifier</param>
    /// <param name="orderId">Order identifier, for the exchange log</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the refunds
    /// </returns>
    public virtual async Task<IList<RefundDetails>> GetRefundsAsync(GoPayCredentials credentials, string paymentId, int? orderId = null)
    {
        EnsureComplete(credentials);
        if (string.IsNullOrWhiteSpace(paymentId))
            throw new GoPayApiException("GoPay was not asked: there is no payment identifier");

        var uri = GetUri(credentials, $"payments/{Uri.EscapeDataString(paymentId.Trim())}/refunds");
        var response = await SendAuthorizedAsync(credentials, HttpMethod.Get, uri, orderId: orderId, paymentId: paymentId.Trim());

        if (!GoPayJson.TryParse(response.Content, out var token) || token is not JArray items)
            throw CreateUnreadableException(response, "it is not a JSON array");

        try
        {
            //a refund without an identifier cannot be told from the others
            return items.OfType<JObject>()
                .Select(item => GoPayJson.ToObject<RefundDetails>(item))
                .Where(refund => !string.IsNullOrWhiteSpace(refund?.Id))
                .ToList();
        }
        catch (Exception exception)
        {
            throw CreateUnreadableException(response, exception.Message, exception);
        }
    }

    /// <summary>
    /// Get the public keys GoPay signs webhooks with
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the keys
    /// </returns>
    public virtual async Task<IList<SigningKey>> GetWebhookKeysAsync(GoPayCredentials credentials)
    {
        EnsureComplete(credentials);

        var response = await SendAuthorizedAsync(credentials, HttpMethod.Get, GetUri(credentials, "webhooks/public-keys"));
        var keySet = Read<SigningKeySet>(response).Value;
        if (keySet.Keys is null)
            throw CreateUnreadableException(response, "it has no list of keys");

        return keySet.Keys.Where(key => !string.IsNullOrWhiteSpace(key?.KeyId)).ToList();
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
    public virtual async Task<IList<EventDetails>> GetEventsAsync(GoPayCredentials credentials, DateTime occurredAfterUtc, string types = null)
    {
        EnsureComplete(credentials);

        var occurredAfter = occurredAfterUtc.Kind == DateTimeKind.Local ? occurredAfterUtc.ToUniversalTime() : occurredAfterUtc;
        var query = new List<string>();
        types ??= GoPayDefaults.EventTypes;
        if (!string.IsNullOrWhiteSpace(types))
        {
            //the list is written the way GoPay documents it (type=payments.*,refunds.*)
            var typeList = string.Join(',', types.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(type => Uri.EscapeDataString(type).Replace("%2A", "*")));
            query.Add($"type={typeList}");
        }

        query.Add($"occurred_after={Uri.EscapeDataString(occurredAfter.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture))}");
        query.Add($"max_items={EventPageSize}");

        var uri = GetUri(credentials, $"eshops/{Uri.EscapeDataString(credentials.GoId.Trim())}/events?{string.Join('&', query)}");
        var events = new List<EventDetails>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (uri is not null)
        {
            var response = await SendAuthorizedAsync(credentials, HttpMethod.Get, uri);
            var page = Read<EventList>(response).Value;
            if (page.Items is null)
                throw CreateUnreadableException(response, "it has no list of events");

            events.AddRange(page.Items.Where(item => item is not null));

            visited.Add(uri.AbsoluteUri);
            uri = GetNextPageUri(credentials, response, uri, page.NextPageUrl);
            if (uri is not null && (visited.Contains(uri.AbsoluteUri) || visited.Count >= GoPayDefaults.EventPageLimit))
                throw CreateUnreadableException(response, $"the pages of the event log do not end (stopped after {visited.Count})");
        }

        return events;
    }

    #endregion

    #region Properties

    /// <summary>
    /// Gets the scopes requested with every access token (space-separated)
    /// </summary>
    protected virtual string Scopes => GoPayDefaults.Scopes;

    /// <summary>
    /// Gets the number of events asked for in one page of the event log
    /// </summary>
    protected virtual int EventPageSize => GoPayDefaults.EventPageSize;

    /// <summary>
    /// Gets the time limit of one call to GoPay
    /// </summary>
    protected virtual TimeSpan RequestTimeout => GoPayDefaults.RequestTimeout;

    /// <summary>
    /// Gets the current date and time
    /// </summary>
    protected virtual DateTime UtcNow => DateTime.UtcNow;

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents an answer of GoPay
    /// </summary>
    /// <param name="StatusCode">HTTP status</param>
    /// <param name="IsSuccess">Whether the status reports success</param>
    /// <param name="Content">Content</param>
    /// <param name="Method">HTTP method of the request</param>
    /// <param name="Path">Path of the request</param>
    private sealed record GoPayResponse(int StatusCode, bool IsSuccess, string Content, string Method, string Path);

    #endregion
}

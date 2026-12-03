using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the access tokens held in the memory of this application instance, with the scopes they are requested for.
/// Tokens are never stored anywhere else. A token is held per environment and Client ID
/// </summary>
/// <remarks>
/// This class is registered as a singleton
/// </remarks>
public class GoPayTokenCache
{
    #region Fields

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (string Scopes, string SecretHash)> _scopes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, (AccessToken AccessToken, string SecretHash)> _tokens = new(StringComparer.Ordinal);

    #endregion

    #region Utilities

    /// <summary>
    /// Get the key the token of the credentials is held under
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>Key</returns>
    private static string GetKey(GoPayCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        return $"{(credentials.IsProduction ? "production" : "test")}:{credentials.ClientId?.Trim()}";
    }

    /// <summary>
    /// Get the fingerprint of the Client Secret. A token obtained with another secret is not handed out
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>Fingerprint</returns>
    private static string GetSecretHash(GoPayCredentials credentials)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(credentials.ClientSecret ?? string.Empty)));
    }

    #endregion

    #region Methods

    /// <summary>
    /// Get the access token held for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>Access token; null when none is held</returns>
    public virtual AccessToken Get(GoPayCredentials credentials)
    {
        return _tokens.TryGetValue(GetKey(credentials), out var held) && held.SecretHash == GetSecretHash(credentials)
            ? held.AccessToken
            : null;
    }

    /// <summary>
    /// Hold an access token for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="accessToken">Access token</param>
    public virtual void Set(GoPayCredentials credentials, AccessToken accessToken)
    {
        if (accessToken is null)
        {
            Remove(credentials);
            return;
        }

        _tokens[GetKey(credentials)] = (accessToken, GetSecretHash(credentials));
    }

    /// <summary>
    /// Forget the access token held for the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    public virtual void Remove(GoPayCredentials credentials)
    {
        _tokens.TryRemove(GetKey(credentials), out _);
    }

    /// <summary>
    /// Get the scopes GoPay grants to the credentials, when it was found that it refuses a request for all of them
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <returns>Scopes (space-separated); null when all the scopes are to be asked for</returns>
    public virtual string GetScopes(GoPayCredentials credentials)
    {
        return _scopes.TryGetValue(GetKey(credentials), out var held) && held.SecretHash == GetSecretHash(credentials)
            ? held.Scopes
            : null;
    }

    /// <summary>
    /// Keep the scopes GoPay grants to the credentials
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="scopes">Scopes (space-separated); null when all the scopes are to be asked for</param>
    public virtual void SetScopes(GoPayCredentials credentials, string scopes)
    {
        if (string.IsNullOrWhiteSpace(scopes))
            _scopes.TryRemove(GetKey(credentials), out _);
        else
            _scopes[GetKey(credentials)] = (scopes, GetSecretHash(credentials));
    }

    /// <summary>
    /// Wait for the right to request a new access token for the credentials, so that callers who need one at the
    /// same moment make one request to GoPay
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="timeout">The longest time to wait</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the right, to be disposed of when done; null when the wait took too long
    /// </returns>
    public virtual async Task<IDisposable> LockAsync(GoPayCredentials credentials, TimeSpan timeout)
    {
        var semaphore = _locks.GetOrAdd(GetKey(credentials), _ => new SemaphoreSlim(1, 1));

        return await semaphore.WaitAsync(timeout) ? new Releaser(semaphore) : null;
    }

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents the right to request a new access token
    /// </summary>
    private sealed class Releaser : IDisposable
    {
        private SemaphoreSlim _semaphore;

        public Releaser(SemaphoreSlim semaphore)
        {
            _semaphore = semaphore;
        }

        public void Dispose()
        {
            Interlocked.Exchange(ref _semaphore, null)?.Release();
        }
    }

    #endregion
}

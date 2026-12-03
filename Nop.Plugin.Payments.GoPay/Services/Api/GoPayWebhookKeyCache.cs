using System.Collections.Concurrent;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the memory that holds GoPay's webhook signing keys per account, so that a webhook is checked without a call to GoPay
/// </summary>
/// <remarks>
/// This class is registered as a singleton
/// </remarks>
public class GoPayWebhookKeyCache
{
    #region Fields

    private readonly ConcurrentDictionary<string, (IList<SigningKey> Keys, DateTime FetchedOnUtc)> _keys = new(StringComparer.OrdinalIgnoreCase);
    private readonly GoPayLock _lock = new(StringComparer.OrdinalIgnoreCase);

    #endregion

    #region Methods

    /// <summary>
    /// Get the held keys of an account
    /// </summary>
    /// <param name="accountKey">Key of the account</param>
    /// <returns>Keys and the time they were fetched; no keys and no time when none are held</returns>
    public virtual (IList<SigningKey> Keys, DateTime? FetchedOnUtc) Get(string accountKey)
    {
        return _keys.TryGetValue(accountKey ?? string.Empty, out var held) ? (held.Keys, held.FetchedOnUtc) : (new List<SigningKey>(), null);
    }

    /// <summary>
    /// Hold the keys of an account
    /// </summary>
    /// <param name="accountKey">Key of the account</param>
    /// <param name="keys">Keys</param>
    /// <param name="fetchedOnUtc">Time the keys were fetched</param>
    public virtual void Set(string accountKey, IList<SigningKey> keys, DateTime fetchedOnUtc)
    {
        _keys[accountKey ?? string.Empty] = (keys ?? new List<SigningKey>(), fetchedOnUtc);
    }

    /// <summary>
    /// Wait for the right to fetch the keys of an account, so that webhooks that arrive at the same moment make one request to GoPay
    /// </summary>
    /// <param name="accountKey">Key of the account</param>
    /// <param name="timeout">The longest time to wait</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the right, to be disposed of when done; null when the wait took too long
    /// </returns>
    public virtual async Task<IDisposable> LockAsync(string accountKey, TimeSpan timeout)
    {
        return await _lock.WaitAsync(accountKey ?? string.Empty, timeout);
    }

    #endregion
}

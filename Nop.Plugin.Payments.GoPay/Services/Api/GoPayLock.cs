using System.Collections.Concurrent;

namespace Nop.Plugin.Payments.GoPay.Services.Api;

/// <summary>
/// Represents the locks of a memory cache, one per key: callers that miss the same value at the same moment ask GoPay for it once
/// </summary>
internal sealed class GoPayLock
{
    #region Fields

    private readonly ConcurrentDictionary<string, SemaphoreSlim> _semaphores;

    #endregion

    #region Ctor

    public GoPayLock(StringComparer keyComparer)
    {
        _semaphores = new ConcurrentDictionary<string, SemaphoreSlim>(keyComparer);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Wait for the lock of a key
    /// </summary>
    /// <param name="key">Key</param>
    /// <param name="timeout">The longest time to wait</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the lock, to be disposed of when done; null when the wait took too long
    /// </returns>
    public async Task<IDisposable> WaitAsync(string key, TimeSpan timeout)
    {
        var semaphore = _semaphores.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));

        return await semaphore.WaitAsync(timeout) ? new Releaser(semaphore) : null;
    }

    #endregion

    #region Nested classes

    /// <summary>
    /// Represents a held lock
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

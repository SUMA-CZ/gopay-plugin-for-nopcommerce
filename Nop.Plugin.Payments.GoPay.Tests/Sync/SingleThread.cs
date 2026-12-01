using System.Collections.Concurrent;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// Runs asynchronous code so that all of its continuations run on the calling thread, one at a time.
/// Tasks started together then take turns at every point where they really wait (Task.Yield, Task.Delay),
/// without two of them ever touching the single connection of the test database at the same moment
/// </summary>
public static class SingleThread
{
    /// <summary>
    /// Run the action to its end on the calling thread; an exception of the action is thrown to the caller
    /// </summary>
    public static void Run(Func<Task> action)
    {
        var previousContext = SynchronizationContext.Current;
        using var context = new QueueSynchronizationContext();
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            var task = action();
            task.ContinueWith(_ => context.Complete(), TaskScheduler.Default);
            context.RunOnCurrentThread();
            task.GetAwaiter().GetResult();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    private sealed class QueueSynchronizationContext : SynchronizationContext, IDisposable
    {
        private readonly BlockingCollection<(SendOrPostCallback Callback, object State)> _queue = new();

        public override void Post(SendOrPostCallback d, object state)
        {
            try
            {
                _queue.Add((d, state));
            }
            catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
            {
                //the action has ended; a timer that fires afterwards has nobody to wake
            }
        }

        public override void Send(SendOrPostCallback d, object state)
        {
            throw new NotSupportedException("Only posting is supported");
        }

        public void RunOnCurrentThread()
        {
            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
        }

        public void Complete()
        {
            _queue.CompleteAdding();
        }

        public void Dispose()
        {
            _queue.Dispose();
        }
    }
}

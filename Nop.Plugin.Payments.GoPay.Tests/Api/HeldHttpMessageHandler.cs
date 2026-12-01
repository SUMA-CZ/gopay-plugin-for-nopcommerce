using System.Net;
using System.Text;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Stands in for a GoPay that does not answer until the test lets it
/// </summary>
public class HeldHttpMessageHandler : HttpMessageHandler
{
    private readonly TaskCompletionSource<HttpResponseMessage> _answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _asked = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _requestCount;

    /// <summary>
    /// Gets the number of requests that arrived
    /// </summary>
    public int RequestCount => _requestCount;

    /// <summary>
    /// Gets the task that ends when the first request has arrived
    /// </summary>
    public Task Asked => _asked.Task;

    /// <summary>
    /// Answer every request, the waiting ones and the later ones
    /// </summary>
    public void Answer(HttpStatusCode statusCode, string json)
    {
        _answer.TrySetResult(new HttpResponseMessage(statusCode) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requestCount);
        _asked.TrySetResult();

        var answer = await _answer.Task.WaitAsync(cancellationToken);

        //every caller gets an answer of its own
        return new HttpResponseMessage(answer.StatusCode)
        {
            Content = new StringContent(await answer.Content.ReadAsStringAsync(cancellationToken), Encoding.UTF8, "application/json")
        };
    }
}

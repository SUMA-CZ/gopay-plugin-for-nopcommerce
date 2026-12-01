using System.Net;
using System.Text;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Stands in for GoPay: answers each request with the next queued answer and remembers what was sent
/// </summary>
public class StubHttpMessageHandler : HttpMessageHandler
{
    private readonly Queue<Func<SentRequest, HttpResponseMessage>> _responses = new();

    /// <summary>
    /// Gets the requests sent so far, oldest first
    /// </summary>
    public List<SentRequest> Requests { get; } = new();

    /// <summary>
    /// Queue an answer with a JSON body
    /// </summary>
    public StubHttpMessageHandler Respond(HttpStatusCode statusCode, string json = null)
    {
        return Respond(_ =>
        {
            var response = new HttpResponseMessage(statusCode);
            if (json is not null)
                response.Content = new StringContent(json, Encoding.UTF8, "application/json");

            return response;
        });
    }

    /// <summary>
    /// Queue an answer computed from the request; throw from it to simulate a network failure or a timeout
    /// </summary>
    public StubHttpMessageHandler Respond(Func<SentRequest, HttpResponseMessage> response)
    {
        _responses.Enqueue(response);

        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var sentRequest = new SentRequest
        {
            Method = request.Method.Method,
            Uri = request.RequestUri,
            Authorization = request.Headers.Authorization?.ToString(),
            UserAgent = request.Headers.UserAgent.ToString(),
            ContentType = request.Content?.Headers.ContentType?.MediaType,
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken)
        };
        Requests.Add(sentRequest);

        if (!_responses.TryDequeue(out var response))
            throw new InvalidOperationException($"No answer queued for {sentRequest.Method} {sentRequest.Uri}");

        return response(sentRequest);
    }

    /// <summary>
    /// A request that was sent
    /// </summary>
    public class SentRequest
    {
        public string Method { get; set; }

        public Uri Uri { get; set; }

        public string Authorization { get; set; }

        public string UserAgent { get; set; }

        public string ContentType { get; set; }

        public string Body { get; set; }
    }
}

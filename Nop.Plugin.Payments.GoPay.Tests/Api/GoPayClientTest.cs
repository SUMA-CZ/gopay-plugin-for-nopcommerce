using System.Net;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Base class of the client tests: the client on a stub of GoPay, with nothing of nopCommerce behind it
/// </summary>
public abstract class GoPayClientTest
{
    protected static readonly DateTime Start = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    protected StubHttpMessageHandler Http { get; private set; }

    protected RecordingExchangeRecorder Recorder { get; private set; }

    protected GoPayTokenCache TokenCache { get; private set; }

    protected TestGoPayHttpClient Client { get; private set; }

    [SetUp]
    public void SetUpClient()
    {
        Http = new StubHttpMessageHandler();
        Recorder = new RecordingExchangeRecorder();
        TokenCache = new GoPayTokenCache();
        Client = CreateClient(Http);
    }

    [TearDown]
    public void TearDownClient()
    {
        Http.Dispose();
    }

    /// <summary>
    /// Create a client that shares the token cache and the recorder of the test
    /// </summary>
    protected TestGoPayHttpClient CreateClient(HttpMessageHandler handler)
    {
        return new TestGoPayHttpClient(TokenCache, new HttpClient(handler, false), Recorder) { Now = Start };
    }

    /// <summary>
    /// Queue a recorded answer
    /// </summary>
    protected void Respond(HttpStatusCode statusCode, string fixture = null)
    {
        Http.Respond(statusCode, fixture is null ? null : ApiFixtures.Read(fixture));
    }

    /// <summary>
    /// Queue the recorded access token
    /// </summary>
    protected void RespondToken()
    {
        Respond(HttpStatusCode.OK, "token");
    }
}

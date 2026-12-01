using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// The client with the clock, the time limit and the scopes in the hands of the test
/// </summary>
public class TestGoPayHttpClient : GoPayHttpClient
{
    public TestGoPayHttpClient(GoPayTokenCache tokenCache, HttpClient httpClient, IGoPayExchangeRecorder exchangeRecorder)
        : base(tokenCache, httpClient, exchangeRecorder)
    {
    }

    /// <summary>
    /// Gets or sets the current time of the client; null for the real time
    /// </summary>
    public DateTime? Now { get; set; }

    /// <summary>
    /// Gets or sets the time limit of one call
    /// </summary>
    public TimeSpan Timeout { get; set; } = GoPayDefaults.RequestTimeout;

    /// <summary>
    /// Gets or sets the scopes asked for
    /// </summary>
    public string RequestedScopes { get; set; } = GoPayDefaults.Scopes;

    /// <summary>
    /// Gets or sets the number of events asked for in one page; null for the client's own
    /// </summary>
    public int? PageSize { get; set; }

    protected override int EventPageSize => PageSize ?? base.EventPageSize;

    protected override DateTime UtcNow => Now ?? base.UtcNow;

    protected override TimeSpan RequestTimeout => Timeout;

    protected override string Scopes => RequestedScopes;
}

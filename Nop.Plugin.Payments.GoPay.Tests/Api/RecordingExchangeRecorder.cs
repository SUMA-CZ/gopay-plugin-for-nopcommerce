using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Tests.Api;

/// <summary>
/// Keeps in memory what the client reports to the exchange recorder
/// </summary>
public class RecordingExchangeRecorder : IGoPayExchangeRecorder
{
    /// <summary>
    /// Gets the reported exchanges, oldest first
    /// </summary>
    public List<GoPayExchangeRecord> Records { get; } = new();

    /// <summary>
    /// Gets the reported access tokens, oldest first
    /// </summary>
    public List<(GoPayCredentials Credentials, string GrantedScopes, DateTime ObtainedOnUtc, DateTime ExpiresOnUtc)> Tokens { get; } = new();

    /// <summary>
    /// Gets or sets a value indicating whether the recorder fails (an implementation must not, the client survives it anyway)
    /// </summary>
    public bool Fails { get; set; }

    /// <summary>
    /// Gets every text the recorder was given, in one piece
    /// </summary>
    public string Everything => string.Join("\n", Records
        .SelectMany(record => new[] { record.Method, record.Path, record.GoId, record.GoPayPaymentId, record.Error, record.RequestContent, record.ResponseContent })
        .Concat(Tokens.Select(token => $"{token.Credentials} {token.GrantedScopes}"))
        .Where(text => text is not null));

    public Task RecordAsync(GoPayExchangeRecord record)
    {
        if (Fails)
            throw new InvalidOperationException("The recorder failed");

        Records.Add(record);

        return Task.CompletedTask;
    }

    public Task RecordTokenAsync(GoPayCredentials credentials, string grantedScopes, DateTime obtainedOnUtc, DateTime expiresOnUtc)
    {
        if (Fails)
            throw new InvalidOperationException("The recorder failed");

        Tokens.Add((credentials, grantedScopes, obtainedOnUtc, expiresOnUtc));

        return Task.CompletedTask;
    }
}

using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the recorder that keeps the exchanges with GoPay in the database
/// </summary>
public class GoPayExchangeRecorder : IGoPayExchangeRecorder
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly IRepository<GoPayExchange> _exchangeRepository;

    #endregion

    #region Ctor

    public GoPayExchangeRecorder(GoPayAccountStateService accountStateService,
        IRepository<GoPayExchange> exchangeRepository)
    {
        _accountStateService = accountStateService;
        _exchangeRepository = exchangeRepository;
    }

    #endregion

    #region Methods

    /// <summary>
    /// Record an exchange. The content and the error are passed through <see cref="GoPayRedactor.Redact"/>;
    /// the content is kept only when <see cref="GoPayExchangeRecord.RecordContent"/> is set. This method never throws
    /// </summary>
    /// <param name="record">Exchange; with the content as it was sent and received</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task RecordAsync(GoPayExchangeRecord record)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Record on the account state that an access token was obtained. This method never throws
    /// </summary>
    /// <param name="credentials">Credentials the token was obtained with</param>
    /// <param name="grantedScopes">Scopes GoPay granted (space-separated)</param>
    /// <param name="obtainedOnUtc">Date and time the token was obtained</param>
    /// <param name="expiresOnUtc">Date and time the token expires</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task RecordTokenAsync(GoPayCredentials credentials, string grantedScopes, DateTime obtainedOnUtc, DateTime expiresOnUtc)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Delete what is kept longer than allowed: rows older than <see cref="GoPayDefaults.ExchangeRetentionDays"/>,
    /// rows over <see cref="GoPayDefaults.ExchangeRetentionRows"/> and the content of rows older than
    /// <see cref="GoPayDefaults.ExchangeContentRetentionDays"/>
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual Task PruneAsync()
    {
        throw new NotImplementedException();
    }

    #endregion
}

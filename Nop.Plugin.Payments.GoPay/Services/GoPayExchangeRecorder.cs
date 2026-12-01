using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the recorder that keeps the exchanges with GoPay in the database
/// </summary>
public class GoPayExchangeRecorder : IGoPayExchangeRecorder
{
    #region Fields

    //lengths of the bounded columns, see GoPayExchangeBuilder; a longer value would make some databases refuse the row
    private const int GO_ID_LENGTH = 50;
    private const int METHOD_LENGTH = 10;
    private const int PAYMENT_ID_LENGTH = 100;

    //number of rows loaded and saved at once when the old content is removed
    private const int CONTENT_PRUNE_BATCH_SIZE = 500;

    private readonly GoPayAccountStateService _accountStateService;
    private readonly ILogger _logger;
    private readonly IRepository<GoPayExchange> _exchangeRepository;

    #endregion

    #region Ctor

    public GoPayExchangeRecorder(GoPayAccountStateService accountStateService,
        ILogger logger,
        IRepository<GoPayExchange> exchangeRepository)
    {
        _accountStateService = accountStateService;
        _logger = logger;
        _exchangeRepository = exchangeRepository;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Remove the secrets and mask the customer contact data in a text
    /// </summary>
    /// <param name="content">Text as it was sent or received</param>
    /// <returns>Text that is safe to store</returns>
    protected virtual string Redact(string content)
    {
        return GoPayRedactor.Redact(content);
    }

    /// <summary>
    /// Prepare a text for storing. A text that cannot be redacted is not stored at all: nothing unredacted reaches the database
    /// </summary>
    /// <param name="content">Text as it was sent or received</param>
    /// <param name="failure">The exception thrown by the redaction; otherwise left as it is</param>
    /// <returns>Redacted text; null when there is none or when it could not be redacted</returns>
    protected virtual string RedactOrDrop(string content, ref Exception failure)
    {
        if (string.IsNullOrEmpty(content))
            return null;

        try
        {
            var redacted = Redact(content);

            return string.IsNullOrEmpty(redacted) ? null : redacted;
        }
        catch (Exception exception)
        {
            failure ??= exception;

            return null;
        }
    }

    /// <summary>
    /// Shorten a value to the length of its column
    /// </summary>
    /// <param name="value">Value</param>
    /// <param name="length">Length of the column</param>
    /// <returns>Value that fits the column; null when there is none</returns>
    protected virtual string Fit(string value, int length)
    {
        if (string.IsNullOrEmpty(value))
            return null;

        return value.Length <= length ? value : value[..length];
    }

    /// <summary>
    /// Write a failure of the recorder to the system log. A failure to log is ignored: the recorder never throws
    /// </summary>
    /// <param name="message">What failed</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task LogFailureAsync(string message, Exception exception)
    {
        try
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix}: {message}", exception);
        }
        catch
        {
            //the log is not available either
        }
    }

    /// <summary>
    /// Delete the rows older than <see cref="GoPayDefaults.ExchangeRetentionDays"/>
    /// </summary>
    /// <param name="utcNow">Current date and time</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task DeleteOldRowsAsync(DateTime utcNow)
    {
        var createdBeforeUtc = utcNow.AddDays(-GoPayDefaults.ExchangeRetentionDays);

        await _exchangeRepository.DeleteAsync(exchange => exchange.CreatedOnUtc < createdBeforeUtc);
    }

    /// <summary>
    /// Delete the oldest rows over <see cref="GoPayDefaults.ExchangeRetentionRows"/>
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task DeleteRowsOverLimitAsync()
    {
        //identifiers grow with time, so the newest rows are those with the highest identifiers;
        //the first row behind the limit and everything older goes
        var newestIdOverLimit = await _exchangeRepository.Table
            .OrderByDescending(exchange => exchange.Id)
            .Select(exchange => exchange.Id)
            .Skip(GoPayDefaults.ExchangeRetentionRows)
            .FirstOrDefaultAsync();
        if (newestIdOverLimit <= 0)
            return;

        await _exchangeRepository.DeleteAsync(exchange => exchange.Id <= newestIdOverLimit);
    }

    /// <summary>
    /// Remove the content of the rows older than <see cref="GoPayDefaults.ExchangeContentRetentionDays"/>
    /// </summary>
    /// <param name="utcNow">Current date and time</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task DeleteOldContentAsync(DateTime utcNow)
    {
        var createdBeforeUtc = utcNow.AddDays(-GoPayDefaults.ExchangeContentRetentionDays);

        //nopCommerce has no update by a condition, so the rows are loaded and saved in batches.
        //The number of batches is bounded by the number of rows the table may hold
        var batches = GoPayDefaults.ExchangeRetentionRows / CONTENT_PRUNE_BATCH_SIZE + 1;
        for (var batch = 0; batch < batches; batch++)
        {
            var exchanges = await _exchangeRepository.Table
                .Where(exchange => exchange.CreatedOnUtc < createdBeforeUtc
                    && (exchange.RequestContent != null || exchange.ResponseContent != null))
                .OrderBy(exchange => exchange.Id)
                .Take(CONTENT_PRUNE_BATCH_SIZE)
                .ToListAsync();
            if (!exchanges.Any())
                return;

            foreach (var exchange in exchanges)
            {
                exchange.RequestContent = null;
                exchange.ResponseContent = null;
            }

            await _exchangeRepository.UpdateAsync(exchanges, false);
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Record an exchange. The content and the error are passed through <see cref="GoPayRedactor.Redact"/>;
    /// the content is kept only when <see cref="GoPayExchangeRecord.RecordContent"/> is set. This method never throws
    /// </summary>
    /// <param name="record">Exchange; with the content as it was sent and received</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task RecordAsync(GoPayExchangeRecord record)
    {
        try
        {
            if (record is null)
                return;

            Exception redactionFailure = null;
            var exchange = new GoPayExchange
            {
                CreatedOnUtc = record.CreatedOnUtc == default ? DateTime.UtcNow : record.CreatedOnUtc,
                Direction = record.Direction,
                IsProduction = record.IsProduction,
                GoId = Fit(record.GoId?.Trim(), GO_ID_LENGTH),
                Method = Fit(record.Method, METHOD_LENGTH),
                Path = string.IsNullOrEmpty(record.Path) ? null : record.Path,
                StatusCode = record.StatusCode,
                DurationMilliseconds = record.DurationMilliseconds,
                OrderId = record.OrderId,
                GoPayPaymentId = Fit(record.GoPayPaymentId, PAYMENT_ID_LENGTH),
                Error = RedactOrDrop(record.Error, ref redactionFailure),

                //the content is not even redacted, let alone stored, while the debug log is off
                RequestContent = record.RecordContent ? RedactOrDrop(record.RequestContent, ref redactionFailure) : null,
                ResponseContent = record.RecordContent ? RedactOrDrop(record.ResponseContent, ref redactionFailure) : null
            };

            await _exchangeRepository.InsertAsync(exchange, false);

            if (redactionFailure is not null)
                await LogFailureAsync($"An exchange with GoPay was recorded without its texts, because they could not be redacted ({exchange.Method} {exchange.Path}).", redactionFailure);
        }
        catch (Exception exception)
        {
            //a failure to record must not affect a payment
            await LogFailureAsync("An exchange with GoPay could not be recorded.", exception);
        }
    }

    /// <summary>
    /// Record on the account state that an access token was obtained. This method never throws
    /// </summary>
    /// <param name="credentials">Credentials the token was obtained with</param>
    /// <param name="grantedScopes">Scopes GoPay granted (space-separated)</param>
    /// <param name="obtainedOnUtc">Date and time the token was obtained</param>
    /// <param name="expiresOnUtc">Date and time the token expires</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task RecordTokenAsync(GoPayCredentials credentials, string grantedScopes, DateTime obtainedOnUtc, DateTime expiresOnUtc)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(credentials?.GoId))
                return;

            await _accountStateService.UpdateAsync(credentials.IsProduction, credentials.GoId, accountState =>
            {
                accountState.GrantedScopes = grantedScopes;
                accountState.TokenObtainedOnUtc = obtainedOnUtc;
                accountState.TokenExpiresOnUtc = expiresOnUtc;
            });
        }
        catch (Exception exception)
        {
            await LogFailureAsync("An access token obtained from GoPay could not be recorded on the account state.", exception);
        }
    }

    /// <summary>
    /// Delete what is kept longer than allowed: rows older than <see cref="GoPayDefaults.ExchangeRetentionDays"/>,
    /// rows over <see cref="GoPayDefaults.ExchangeRetentionRows"/> and the content of rows older than
    /// <see cref="GoPayDefaults.ExchangeContentRetentionDays"/>. A failure is written to the system log; this method never throws
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task PruneAsync()
    {
        try
        {
            var utcNow = DateTime.UtcNow;

            await DeleteOldRowsAsync(utcNow);
            await DeleteRowsOverLimitAsync();
            await DeleteOldContentAsync(utcNow);
        }
        catch (Exception exception)
        {
            await LogFailureAsync("The record of the exchanges with GoPay could not be pruned.", exception);
        }
    }

    #endregion
}

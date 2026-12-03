using System.Text;
using Microsoft.AspNetCore.Http;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that receives GoPay's webhooks: the signature is checked, the event is stored and the payment
/// it names is brought in step. A webhook only says that something changed; what changed is read from GoPay
/// </summary>
public class GoPayWebhookService
{
    #region Fields

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayEventRecordService _eventRecordService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly GoPayWebhookKeyCache _keyCache;
    private readonly ILogger _logger;

    #endregion

    #region Ctor

    public GoPayWebhookService(GoPayAccountStateService accountStateService,
        GoPayEventRecordService eventRecordService,
        GoPayHttpClient goPayHttpClient,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        GoPayWebhookKeyCache keyCache,
        ILogger logger)
    {
        _accountStateService = accountStateService;
        _eventRecordService = eventRecordService;
        _goPayHttpClient = goPayHttpClient;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _keyCache = keyCache;
        _logger = logger;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Read the event of a webhook
    /// </summary>
    /// <param name="body">Request body</param>
    /// <returns>Event; null when the body is not an event with an identifier</returns>
    protected virtual EventDetails ReadEvent(byte[] body)
    {
        try
        {
            if (!GoPayJson.TryParse(Encoding.UTF8.GetString(body), out var json))
                return null;

            var goPayEvent = GoPayJson.ToObject<EventDetails>(json, true);

            return string.IsNullOrWhiteSpace(goPayEvent?.Id) || goPayEvent.Id.Length > GoPayDefaults.ColumnLength.EventId ? null : goPayEvent;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Get the accounts a webhook can come from: the account the payment it names was created with, when the shop knows
    /// the payment (a webhook does not say which e-shop it is for); otherwise every configured account
    /// </summary>
    /// <param name="payment">Payment record; null when the shop does not know the payment</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the credentials
    /// </returns>
    protected virtual async Task<IList<GoPayCredentials>> GetAccountsAsync(GoPayPayment payment)
    {
        if (payment is not null)
        {
            var credentials = await _settingsProvider.GetCredentialsAsync(payment.StoreId, payment.IsProduction, payment.GoId);

            return credentials is null ? new List<GoPayCredentials>() : new List<GoPayCredentials> { credentials };
        }

        return await _settingsProvider.GetAllCredentialsAsync();
    }

    /// <summary>
    /// Get GoPay's signing keys of an account. The held keys are used; GoPay is asked when none are held or when the
    /// signature names a key that is not among them (keys are rotated), at most once in <see cref="GoPayDefaults.WebhookKeyRefetchInterval"/>
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="keyId">Identifier of the key the signature names</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the keys; empty when there are none
    /// </returns>
    protected virtual async Task<IList<SigningKey>> GetKeysAsync(GoPayCredentials credentials, string keyId)
    {
        bool needFetch(IList<SigningKey> heldKeys, DateTime? heldSinceUtc) => heldKeys.All(key => key.KeyId != keyId) &&
            !(heldSinceUtc > DateTime.UtcNow - GoPayDefaults.WebhookKeyRefetchInterval);

        var (keys, fetchedOnUtc) = _keyCache.Get(credentials.AccountKey);
        if (!needFetch(keys, fetchedOnUtc))
            return keys;

        //nobody waits longer than one request may take
        using var keyLock = await _keyCache.LockAsync(credentials.AccountKey, GoPayDefaults.RequestTimeout);

        (keys, fetchedOnUtc) = _keyCache.Get(credentials.AccountKey);
        if (!needFetch(keys, fetchedOnUtc))
            return keys;

        try
        {
            keys = await _goPayHttpClient.GetWebhookKeysAsync(credentials);
        }
        catch (GoPayApiException)
        {
            //without the key the signature cannot be checked now; GoPay sends the webhook again.
            //The keys held so far stay: anybody can name a key that does not exist, and webhooks signed with a good one are still checked
        }

        //the time is held also after a failure, so that the next webhook does not ask at once
        _keyCache.Set(credentials.AccountKey, keys, DateTime.UtcNow);

        return keys;
    }

    /// <summary>
    /// Record a refused webhook with the accounts it could have been for, and write it to the system log
    /// </summary>
    /// <param name="accounts">Accounts</param>
    /// <param name="reason">Why the webhook was refused</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task RefuseAsync(IList<GoPayCredentials> accounts, string reason)
    {
        try
        {
            foreach (var credentials in accounts)
            {
                var accountState = await _accountStateService.GetAsync(credentials.IsProduction, credentials.GoId);
                if (accountState?.LastRefusedWebhookOnUtc > DateTime.UtcNow - GoPayDefaults.WebhookRefusalInterval)
                    continue;

                await _accountStateService.UpdateAsync(credentials.IsProduction, credentials.GoId, state =>
                {
                    state.LastRefusedWebhookOnUtc = DateTime.UtcNow;
                    state.LastRefusedWebhookReason = reason;
                });
            }

            await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} A webhook was refused and ignored: {reason}.");
        }
        catch
        {
            //the webhook is refused all the same
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Receive a webhook. The signature is checked with GoPay's keys before anything else; a webhook that fails the check
    /// is ignored and logged. The event is then stored (an event seen before, by webhook or in the event log, is not stored
    /// again) and its payment is checked with GoPay. An event whose payment could not be checked stays stored and is
    /// processed by the task that reads the event log.
    /// GoPay waits up to 25 seconds and repeats a webhook that was not answered with 2xx
    /// </summary>
    /// <param name="body">Request body exactly as it was received</param>
    /// <param name="signature">Value of the header X-GoPay-Signature</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the HTTP status to answer with (200 once the event is stored, 400 for a body that is not
    /// an event, 401 for a signature that was not accepted, 500 when the event could not be stored), the account the
    /// webhook was accepted for and the reason of a refusal
    /// </returns>
    public virtual async Task<(int StatusCode, GoPayCredentials Account, string Reason)> ReceiveAsync(byte[] body, string signature)
    {
        body ??= [];
        var goPayEvent = ReadEvent(body);
        var paymentId = goPayEvent?.Data?.PaymentId?.Trim();
        var payment = string.IsNullOrEmpty(paymentId) || paymentId.Length > GoPayDefaults.ColumnLength.GoPayPaymentId
            ? null
            : await _paymentRecordService.GetByGoPayPaymentIdAsync(paymentId);
        var accounts = await GetAccountsAsync(payment);

        //the signature first: nothing of an unsigned request is acted on or stored
        if (!GoPayWebhookSignatureVerifier.TryReadKeyId(signature, out var keyId, out var reason))
        {
            await RefuseAsync(accounts, reason);

            return (StatusCodes.Status401Unauthorized, null, reason);
        }

        GoPayCredentials account = null;
        reason = "no GoPay account is configured whose keys could check the signature";
        foreach (var credentials in accounts)
        {
            if (GoPayWebhookSignatureVerifier.Verify(signature, body, await GetKeysAsync(credentials, keyId), out reason))
            {
                account = credentials;
                break;
            }
        }

        if (account is null)
        {
            await RefuseAsync(accounts, reason);

            return (StatusCodes.Status401Unauthorized, null, reason);
        }

        if (goPayEvent is null)
            return (StatusCodes.Status400BadRequest, account, "the body is not an event");

        //an event about a payment that names none cannot be acted on. It is not stored either: the event log has the same event
        //under the same identifier, and what is stored once is not stored from there again
        if (string.IsNullOrEmpty(paymentId) && GoPayDefaults.EventType.Checked.Contains(goPayEvent.Type, StringComparer.OrdinalIgnoreCase))
        {
            var missing = $"the event {goPayEvent.Id} names no payment and is left to the event log";
            await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} A webhook was accepted, but {missing}.");

            return (StatusCodes.Status200OK, account, missing);
        }

        GoPayEvent stored;
        try
        {
            await _accountStateService.UpdateAsync(account.IsProduction, account.GoId, state => state.LastWebhookOnUtc = DateTime.UtcNow);

            await _eventRecordService.TryInsertAsync(new GoPayEvent
            {
                EventId = goPayEvent.Id,
                Type = (goPayEvent.Type ?? string.Empty).Length <= GoPayDefaults.ColumnLength.EventType ? goPayEvent.Type ?? string.Empty : goPayEvent.Type[..GoPayDefaults.ColumnLength.EventType],
                OccurredOnUtc = goPayEvent.OccurredAt == default ? DateTime.UtcNow : goPayEvent.OccurredAt,
                GoPayPaymentId = string.IsNullOrEmpty(paymentId) || paymentId.Length > GoPayDefaults.ColumnLength.GoPayPaymentId ? null : paymentId,
                GoPayRefundId = goPayEvent.Data?.RefundId?.Trim() is { Length: > 0 } refundId && refundId.Length <= GoPayDefaults.ColumnLength.GoPayRefundId ? refundId : null,
                Source = GoPayEventSource.Webhook,
                IsProduction = account.IsProduction,
                GoId = account.GoId,
                ReceivedOnUtc = DateTime.UtcNow
            });
            stored = await _eventRecordService.GetByEventIdAsync(goPayEvent.Id);
        }
        catch (Exception exception)
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} The event {goPayEvent.Id} of a webhook could not be stored. {exception.Message}", exception);

            return (StatusCodes.Status500InternalServerError, account, exception.Message);
        }

        //stored: GoPay is told so whatever the status check ends with. An event seen before needs nothing more
        if (stored is null || stored.ProcessedOnUtc is not null)
            return (StatusCodes.Status200OK, account, null);

        try
        {
            //a type the plugin does not know asks for nothing, neither does an event that names no payment
            var completed = !GoPayDefaults.EventType.Checked.Contains(stored.Type, StringComparer.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(stored.GoPayPaymentId);
            if (!completed)
            {
                var result = await _synchronizer.SynchronizeAsync(stored.GoPayPaymentId, GoPayDefaults.SignalSource.WEBHOOK);
                completed = result is not null && result.Outcome != GoPaySyncOutcome.NotChecked;
            }

            if (completed)
                await _eventRecordService.MarkProcessedAsync(stored);
        }
        catch (Exception exception)
        {
            //the event stays unprocessed and the task that reads the event log tries again
            await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} The event {goPayEvent.Id} of a webhook was stored and could not be processed yet. {exception.Message}", exception);
        }

        return (StatusCodes.Status200OK, account, null);
    }

    #endregion
}

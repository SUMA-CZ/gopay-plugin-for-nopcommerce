using System.Globalization;
using System.Runtime.ExceptionServices;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Logging;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that reads GoPay's event log and acts on the events not seen yet
/// </summary>
public class GoPayEventService
{
    #region Fields

    //the states in which the event log of an account that is no longer active is still read for a payment
    private static readonly string[] _openPaymentStates = [GoPayDefaults.PaymentState.CREATED, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN];

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayEventRecordService _eventRecordService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayRefundRecordService _refundRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly ILogger _logger;

    #endregion

    #region Ctor

    public GoPayEventService(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayEventRecordService eventRecordService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayRefundRecordService refundRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer,
        ILogger logger)
    {
        _accountStateService = accountStateService;
        _alertService = alertService;
        _eventRecordService = eventRecordService;
        _goPayHttpClient = goPayHttpClient;
        _localeService = localeService;
        _paymentRecordService = paymentRecordService;
        _refundRecordService = refundRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
        _logger = logger;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Get a value indicating whether a record belongs to an account
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="isProduction">Whether the record belongs to the production environment</param>
    /// <param name="goId">GoID of the record</param>
    /// <returns>Whether the record belongs to the account</returns>
    protected virtual bool IsOfAccount(GoPayCredentials credentials, bool isProduction, string goId)
    {
        return credentials.IsProduction == isProduction && string.Equals(credentials.GoId, goId?.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Shorten a value to the length of its column; a longer value would make some databases refuse the row
    /// </summary>
    /// <param name="value">Value</param>
    /// <param name="length">Length of the column, see <see cref="GoPayDefaults.ColumnLength"/></param>
    /// <returns>Value that fits the column; null when there is none</returns>
    protected virtual string Fit(string value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Length <= length ? value : value[..length];
    }

    /// <summary>
    /// Get the words an account is named with in a text for the merchant
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the GoID with its environment
    /// </returns>
    protected virtual async Task<string> GetAccountNameAsync(GoPayCredentials credentials)
    {
        return await GetAccountNameAsync(credentials.IsProduction, credentials.GoId);
    }

    /// <summary>
    /// Get the words an account is named with in a text for the merchant
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the GoID with its environment
    /// </returns>
    protected virtual async Task<string> GetAccountNameAsync(bool isProduction, string goId)
    {
        //an account can serve several stores, so its texts are in the first language of the shop
        return await GetAccountNameAsync(isProduction, goId, 0);
    }

    /// <summary>
    /// Get the words an account is named with in a text for the merchant of a store
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID</param>
    /// <param name="storeId">Store identifier; 0 for the first language of the shop</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the GoID with its environment
    /// </returns>
    protected virtual async Task<string> GetAccountNameAsync(bool isProduction, string goId, int storeId)
    {
        return await _localeService.GetMerchantTextAsync(isProduction
            ? "Plugins.Payments.GoPay.Events.Account.Production"
            : "Plugins.Payments.GoPay.Events.Account.Test", storeId, goId);
    }

    /// <summary>
    /// Get the accounts whose event log is to be read: the account that is active in each store, and every other account
    /// a payment that is still open was created with, as long as its credentials are stored
    /// </summary>
    /// <param name="openPayments">Payments that are still open</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the credentials, one per account
    /// </returns>
    protected virtual async Task<IList<GoPayCredentials>> GetAccountsAsync(IList<GoPayPayment> openPayments)
    {
        var accounts = new Dictionary<string, GoPayCredentials>(StringComparer.OrdinalIgnoreCase);
        foreach (var credentials in await _settingsProvider.GetAllCredentialsAsync(true))
            accounts.TryAdd(credentials.AccountKey, credentials);

        //the merchant switched the environment or changed the GoID while a payment was under way (EDG-6)
        var notStored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var payment in openPayments)
        {
            var accountKey = GoPayCredentials.GetAccountKey(payment.IsProduction, payment.GoId);
            if (string.IsNullOrWhiteSpace(payment.GoId) || accounts.ContainsKey(accountKey) || !notStored.Add($"{payment.StoreId}:{accountKey}"))
                continue;

            var credentials = await _settingsProvider.GetCredentialsAsync(payment.StoreId, payment.IsProduction, payment.GoId);
            if (credentials is not null)
                accounts.TryAdd(credentials.AccountKey, credentials);
        }

        return accounts.Values.ToList();
    }

    /// <summary>
    /// Get the time the events of an account are read from: the cursor less <see cref="GoPayDefaults.EventLogCursorMargin"/>.
    /// An account that was never read has no cursor; it starts at the creation of its oldest open payment, without one at the current time
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="cursorUtc">Stored cursor; null when the account was never read</param>
    /// <param name="openPayments">Payments that are still open</param>
    /// <param name="utcNow">Current date and time</param>
    /// <returns>The cursor to start from and the time to ask GoPay for</returns>
    protected virtual (DateTime CursorUtc, DateTime OccurredAfterUtc) GetReadStart(GoPayCredentials credentials, DateTime? cursorUtc,
        IList<GoPayPayment> openPayments, DateTime utcNow)
    {
        var startUtc = cursorUtc ?? openPayments
            .Where(payment => IsOfAccount(credentials, payment.IsProduction, payment.GoId))
            .Select(payment => (DateTime?)payment.CreatedOnUtc)
            .Min() ?? utcNow;

        //the margin covers an event recorded later than it occurred and a clock of the shop that differs from GoPay's
        var occurredAfterUtc = startUtc - GoPayDefaults.EventLogCursorMargin;
        var oldestKeptUtc = utcNow.AddDays(-GoPayDefaults.EventRetentionDays);

        return (startUtc, occurredAfterUtc < oldestKeptUtc ? oldestKeptUtc : occurredAfterUtc);
    }

    /// <summary>
    /// Read the event log of an account to its last page, store the events not seen yet and only then move the cursor
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="openPayments">Payments that are still open</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task ReadAccountAsync(GoPayCredentials credentials, IList<GoPayPayment> openPayments)
    {
        var utcNow = DateTime.UtcNow;
        var accountState = await _accountStateService.GetAsync(credentials.IsProduction, credentials.GoId);
        var (cursorUtc, occurredAfterUtc) = GetReadStart(credentials, accountState?.EventLogCursorUtc, openPayments, utcNow);

        //all pages or an exception: an incomplete walk stores nothing and leaves the cursor where it was
        var events = (await _goPayHttpClient.GetEventsAsync(credentials, occurredAfterUtc, GoPayDefaults.EventTypes)).Where(item => item is not null).ToList();

        foreach (var item in events.OrderBy(item => item.OccurredAt))
        {
            //an event is told from the others by its identifier only; without a usable one it cannot be stored
            if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > GoPayDefaults.ColumnLength.EventId)
                continue;

            //an event seen before (the margin, a webhook, another application instance) is not stored again
            await _eventRecordService.TryInsertAsync(new GoPayEvent
            {
                EventId = item.Id,
                Type = Fit(item.Type, GoPayDefaults.ColumnLength.EventType) ?? string.Empty,
                OccurredOnUtc = item.OccurredAt,
                GoPayPaymentId = Fit(item.Data?.PaymentId, GoPayDefaults.ColumnLength.GoPayPaymentId),
                GoPayRefundId = Fit(item.Data?.RefundId, GoPayDefaults.ColumnLength.GoPayRefundId),
                Source = GoPayEventSource.EventLog,
                IsProduction = credentials.IsProduction,
                GoId = credentials.GoId,
                ReceivedOnUtc = utcNow
            });
        }

        //without an event the cursor of a first run is where the run started, so that the next run goes on from there
        if (events.Any())
            cursorUtc = events.Max(item => item.OccurredAt);

        await _accountStateService.UpdateAsync(credentials.IsProduction, credentials.GoId, state =>
        {
            //the cursor never moves back, whichever of two overlapping runs finishes last
            if (state.EventLogCursorUtc is null || state.EventLogCursorUtc < cursorUtc)
                state.EventLogCursorUtc = cursorUtc;

            state.EventLogReadOnUtc = utcNow;
            state.EventLogSucceededOnUtc = utcNow;
            state.EventLogError = null;

            //reading the log of the GoID proves the credentials: an account nobody could ask GoPay about is known to work now
            if (state is { CredentialsAccepted: false, CredentialsCheckedOnUtc: null })
            {
                state.CredentialsAccepted = true;
                state.CredentialsCheckedOnUtc = utcNow;
                state.CredentialsError = null;
            }
        });

        //the log can be read: a later failure counts from its own start, whichever store the alert was raised for
        var storeId = await _settingsProvider.GetOnlyStoreIdAsync(credentials.IsProduction, credentials.GoId);
        await _alertService.ResolveAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, key: credentials.AccountKey);
        if (storeId.HasValue)
            await _alertService.ResolveAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, storeId, credentials.AccountKey);
    }

    /// <summary>
    /// Keep on the account state that its event log could not be read or its events could not be processed.
    /// Credentials that GoPay rejected are marked as not accepted; the merchant is alerted when that is news.
    /// Any other failure is reported to the alert service, which alerts once the log has been unreadable for
    /// <see cref="GoPayDefaults.EventLogUnreadableAfter"/>
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="message">What failed, with GoPay's own answer</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task SaveFailureAsync(GoPayCredentials credentials, string message, Exception exception)
    {
        await _accountStateService.UpdateAsync(credentials.IsProduction, credentials.GoId, state =>
        {
            state.EventLogReadOnUtc = DateTime.UtcNow;
            state.EventLogError = message;
        });

        //an account of one store is the business of that store: its alerts go where the settings of the store say
        var storeId = await _settingsProvider.GetOnlyStoreIdAsync(credentials.IsProduction, credentials.GoId);
        var accountName = await GetAccountNameAsync(credentials.IsProduction, credentials.GoId, storeId ?? 0);

        if (exception is not GoPayApiException { CredentialsRejected: true } apiException)
        {
            //the alert service raises it once the failures have lasted long enough, and not again while they go on
            await _alertService.RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, new GoPayAlertContext
            {
                Key = credentials.AccountKey,
                StoreId = storeId,
                Message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.Unreadable", storeId ?? 0, accountName),
                GoPayDetails = (exception as GoPayApiException)?.GoPayDetails ?? exception.Message
            });

            return;
        }

        //an account with rejected credentials is not read again until the configuration page is saved, so this is once per rejection
        if (!await _accountStateService.SetCredentialsRejectedAsync(credentials.IsProduction, credentials.GoId, apiException.GoPayDetails))
            return;

        await _alertService.RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
        {
            Key = credentials.AccountKey,
            StoreId = storeId,
            Message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.CredentialsRejected", storeId ?? 0, accountName),
            GoPayDetails = apiException.GoPayDetails
        });
    }

    /// <summary>
    /// Give up a stored event whose payment cannot be checked and will not be by trying again: one entry in the system log;
    /// the caller marks the event as processed
    /// </summary>
    /// <param name="goPayEvent">Event</param>
    /// <param name="result">Result of the status check of its payment</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task GiveUpAsync(GoPayEvent goPayEvent, GoPaySyncResult result)
    {
        try
        {
            var message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.GivenUp", result.Payment?.StoreId ?? 0,
                goPayEvent.EventId, goPayEvent.Type, goPayEvent.GoPayPaymentId,
                goPayEvent.ReceivedOnUtc.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture), result.Message);
            await _logger.WarningAsync($"{GoPayDefaults.LogPrefix} {message?.Trim()}");
        }
        catch
        {
            //a log that cannot be written does not keep the event in the queue
        }
    }

    /// <summary>
    /// Process the stored events of an account that were not processed yet, oldest first. An event is marked as processed
    /// when the status check of its payment was completed; otherwise it stays for the next run.
    /// An event whose payment cannot be checked for a reason that does not pass (GoPay does not know the payment, the credentials
    /// it was created with are no longer stored) stays only until it is older than <see cref="GoPayDefaults.UnprocessableEventAge"/>
    /// </summary>
    /// <param name="isProduction">Whether it is an account of the production environment; otherwise of the test environment</param>
    /// <param name="goId">GoID of the account</param>
    /// <param name="checkedPayments">Payments checked in this run (by GoPay payment identifier), with the result of the check; null when the check threw</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task ProcessEventsAsync(bool isProduction, string goId, IDictionary<string, GoPaySyncResult> checkedPayments)
    {
        var events = (await _eventRecordService.GetUnprocessedAsync())
            .Where(goPayEvent => goPayEvent.IsProduction == isProduction && string.Equals(goPayEvent.GoId?.Trim(), goId?.Trim(), StringComparison.OrdinalIgnoreCase))
            .ToList();

        var giveUpReceivedBeforeUtc = DateTime.UtcNow - GoPayDefaults.UnprocessableEventAge;
        var processed = 0;
        Exception failure = null;
        foreach (var goPayEvent in events)
        {
            //a type the plugin does not know asks for nothing (NOT-7); neither does an event that names no payment
            var completed = !GoPayDefaults.EventType.Checked.Contains(goPayEvent.Type, StringComparer.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(goPayEvent.GoPayPaymentId);

            if (!completed)
            {
                //one status check per payment and run, however many events the payment has
                if (!checkedPayments.TryGetValue(goPayEvent.GoPayPaymentId, out var result))
                {
                    try
                    {
                        result = await _synchronizer.SynchronizeAsync(goPayEvent.GoPayPaymentId, GoPayDefaults.SignalSource.EVENT_LOG);
                    }
                    catch (Exception exception)
                    {
                        //the events of the other payments are still processed; the run fails at its end
                        failure ??= exception;
                    }

                    checkedPayments[goPayEvent.GoPayPaymentId] = result;
                }

                //a payment the shop does not know needs nothing (NOT-6); a refusal to act will not change by asking again.
                //A check that was not made (GoPay could not be asked, another request is marking the order as paid) is repeated
                completed = result is not null && result.Outcome != GoPaySyncOutcome.NotChecked;

                if (!completed && result is { IsPermanentFailure: true } && goPayEvent.ReceivedOnUtc <= giveUpReceivedBeforeUtc)
                {
                    await GiveUpAsync(goPayEvent, result);
                    completed = true;
                }
            }

            if (!completed)
                continue;

            await _eventRecordService.MarkProcessedAsync(goPayEvent);
            processed++;
        }

        if (processed > 0)
            await _accountStateService.UpdateAsync(isProduction, goId, state => state.EventsProcessed += processed);

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>
    /// Process the stored events of the accounts whose event log is no longer read: their credentials were removed from
    /// the configuration, or they are not active and have no open payment. What was stored before is still handled:
    /// a payment that can be checked is checked, the others are given up after <see cref="GoPayDefaults.UnprocessableEventAge"/>
    /// </summary>
    /// <param name="accounts">Accounts whose event log is read</param>
    /// <param name="checkedPayments">Payments checked in this run (by GoPay payment identifier), with the result of the check</param>
    /// <param name="failures">Failures of the run</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task ProcessEventsOfOtherAccountsAsync(IList<GoPayCredentials> accounts, IDictionary<string, GoPaySyncResult> checkedPayments,
        IList<(string Message, Exception Exception)> failures)
    {
        var otherAccounts = (await _eventRecordService.GetUnprocessedAsync())
            .Where(goPayEvent => !string.IsNullOrWhiteSpace(goPayEvent.GoId) &&
                !accounts.Any(credentials => IsOfAccount(credentials, goPayEvent.IsProduction, goPayEvent.GoId)))
            .Select(goPayEvent => (goPayEvent.IsProduction, GoId: goPayEvent.GoId.Trim()))
            .Distinct()
            .ToList();

        foreach (var (isProduction, goId) in otherAccounts)
        {
            try
            {
                await ProcessEventsAsync(isProduction, goId, checkedPayments);
            }
            catch (Exception exception)
            {
                failures.Add((await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.AccountFailed", 0,
                    await GetAccountNameAsync(isProduction, goId), exception.Message), exception));
            }
        }
    }

    #endregion

    #region Methods

    /// <summary>
    /// Read the event log of every GoPay account that is active in a store or that a payment that is still open
    /// (not paid yet, or with a refund GoPay has not settled) was created with.
    /// For each account the events since the stored cursor less <see cref="GoPayDefaults.EventLogCursorMargin"/> are read to the last page,
    /// the events not seen yet are stored and only then the cursor moves. After that every stored event that was not processed
    /// leads to one status check per payment; an event that could not be processed stays unprocessed for the next run,
    /// unless its payment can never be checked: then it is given up after <see cref="GoPayDefaults.UnprocessableEventAge"/>.
    /// An account whose credentials GoPay rejected is left out until the configuration page is saved again.
    /// The stored events of accounts that are no longer read are processed as well.
    /// A failure of one account does not stop the others. Throws at the end when the log of an account could not be read
    /// or its events could not be processed, so that the schedule task shows the failure.
    /// Two runs at the same time do no harm: an event is stored once and a status check changes an order once
    /// </summary>
    /// <returns>A task that represents the asynchronous operation</returns>
    public virtual async Task ReadEventLogAsync()
    {
        var openPayments = (await _paymentRecordService.GetOpenAsync())
            .Where(payment => _openPaymentStates.Contains(payment.State))
            .ToList();

        //a payment with a refund GoPay has not settled yet is open as well: the event that settles it is still to come
        foreach (var paymentRecordId in (await _refundRecordService.GetRequestedAsync()).Select(refund => refund.PaymentRecordId).Distinct())
        {
            if (openPayments.Any(payment => payment.Id == paymentRecordId))
                continue;

            var payment = await _paymentRecordService.GetByIdAsync(paymentRecordId);
            if (payment is not null)
                openPayments.Add(payment);
        }

        var checkedPayments = new Dictionary<string, GoPaySyncResult>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<(string Message, Exception Exception)>();
        var accounts = await GetAccountsAsync(openPayments);
        foreach (var credentials in accounts)
        {
            try
            {
                //GoPay rejected these credentials and the merchant was alerted then. Asking again would be rejected again,
                //run after run; saving the configuration page checks the credentials with GoPay and brings the account back
                if (await _accountStateService.AreCredentialsRejectedAsync(credentials.IsProduction, credentials.GoId))
                    continue;

                GoPayApiException readFailure = null;
                try
                {
                    await ReadAccountAsync(credentials, openPayments);
                }
                catch (GoPayApiException exception)
                {
                    readFailure = exception;
                    var message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.ReadFailed", 0,
                        await GetAccountNameAsync(credentials), exception.GoPayDetails);
                    failures.Add((message, exception));
                    await SaveFailureAsync(credentials, message, exception);
                }

                //while GoPay does not answer or rejects the credentials, every status check would fail the same way
                if (readFailure is null || (!readFailure.NoAnswer && !readFailure.CredentialsRejected))
                    await ProcessEventsAsync(credentials.IsProduction, credentials.GoId, checkedPayments);
            }
            catch (Exception exception)
            {
                var message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.AccountFailed", 0,
                    await GetAccountNameAsync(credentials), exception.Message);
                failures.Add((message, exception));

                try
                {
                    await SaveFailureAsync(credentials, message, exception);
                }
                catch
                {
                    //the failure is reported at the end of the run anyway
                }
            }
        }

        await ProcessEventsOfOtherAccountsAsync(accounts, checkedPayments, failures);

        if (!failures.Any())
            return;

        //a schedule task that does not throw counts as successful
        throw new NopException(
            await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.RunFailed", 0, string.Join(" ", failures.Select(failure => failure.Message))),
            failures.Count == 1 ? failures[0].Exception : new AggregateException(failures.Select(failure => failure.Exception)));
    }

    #endregion
}

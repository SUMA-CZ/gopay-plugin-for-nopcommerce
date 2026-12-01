using System.Runtime.ExceptionServices;
using Nop.Core;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services.Api;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service that reads GoPay's event log and acts on the events not seen yet
/// </summary>
public class GoPayEventService
{
    #region Fields

    //number of days GoPay keeps an event; nothing older can be read
    private const int EVENT_RETENTION_DAYS = 30;

    //length of the bounded columns of an event, see GoPayEventBuilder; a longer value would make some databases refuse the row
    private const int VALUE_LENGTH = 100;

    //the event types that lead to a status check; an event of any other type is stored, marked as processed and ignored
    private static readonly string[] _knownEventTypes = ["payments.paid", "payments.canceled", "payments.timeouted", "refunds.succeeded", "refunds.failed"];

    //the states in which the event log of an account that is no longer active is still read for a payment
    private static readonly string[] _openPaymentStates = [GoPayDefaults.PaymentState.CREATED, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN];

    private readonly GoPayAccountStateService _accountStateService;
    private readonly GoPayAlertService _alertService;
    private readonly GoPayEventRecordService _eventRecordService;
    private readonly GoPayHttpClient _goPayHttpClient;
    private readonly GoPayLocaleService _localeService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPaySettingsProvider _settingsProvider;
    private readonly GoPaySynchronizer _synchronizer;

    #endregion

    #region Ctor

    public GoPayEventService(GoPayAccountStateService accountStateService,
        GoPayAlertService alertService,
        GoPayEventRecordService eventRecordService,
        GoPayHttpClient goPayHttpClient,
        GoPayLocaleService localeService,
        GoPayPaymentRecordService paymentRecordService,
        GoPaySettingsProvider settingsProvider,
        GoPaySynchronizer synchronizer)
    {
        _accountStateService = accountStateService;
        _alertService = alertService;
        _eventRecordService = eventRecordService;
        _goPayHttpClient = goPayHttpClient;
        _localeService = localeService;
        _paymentRecordService = paymentRecordService;
        _settingsProvider = settingsProvider;
        _synchronizer = synchronizer;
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
    /// Shorten a value to the length of its column
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>Value that fits the column; null when there is none</returns>
    protected virtual string Fit(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Length <= VALUE_LENGTH ? value : value[..VALUE_LENGTH];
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
        //an account can serve several stores, so its texts are in the first language of the shop
        return await _localeService.GetMerchantTextAsync(credentials.IsProduction
            ? "Plugins.Payments.GoPay.Events.Account.Production"
            : "Plugins.Payments.GoPay.Events.Account.Test", 0, credentials.GoId);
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
        var oldestKeptUtc = utcNow.AddDays(-EVENT_RETENTION_DAYS);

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
            if (string.IsNullOrWhiteSpace(item.Id) || item.Id.Length > VALUE_LENGTH)
                continue;

            //an event seen before (the margin, a webhook, another application instance) is not stored again
            await _eventRecordService.TryInsertAsync(new GoPayEvent
            {
                EventId = item.Id,
                Type = Fit(item.Type) ?? string.Empty,
                OccurredOnUtc = item.OccurredAt,
                GoPayPaymentId = Fit(item.Data?.PaymentId),
                GoPayRefundId = Fit(item.Data?.RefundId),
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
        });
    }

    /// <summary>
    /// Keep on the account state that its event log could not be read or its events could not be processed.
    /// Credentials that GoPay rejected are marked as not accepted and the merchant is alerted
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

        if (exception is not GoPayApiException { CredentialsRejected: true } apiException)
            return;

        await _accountStateService.SetCredentialsRejectedAsync(credentials.IsProduction, credentials.GoId, apiException.GoPayDetails);
        await _alertService.RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, new GoPayAlertContext
        {
            Message = await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.CredentialsRejected", 0, await GetAccountNameAsync(credentials)),
            GoPayDetails = apiException.GoPayDetails
        });
    }

    /// <summary>
    /// Process the stored events of an account that were not processed yet, oldest first. An event is marked as processed
    /// when the status check of its payment was completed; otherwise it stays for the next run
    /// </summary>
    /// <param name="credentials">Credentials of the account</param>
    /// <param name="checkedPayments">Payments checked in this run (by GoPay payment identifier), with whether the check was completed</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    protected virtual async Task ProcessEventsAsync(GoPayCredentials credentials, IDictionary<string, bool> checkedPayments)
    {
        var events = (await _eventRecordService.GetUnprocessedAsync())
            .Where(goPayEvent => IsOfAccount(credentials, goPayEvent.IsProduction, goPayEvent.GoId))
            .ToList();

        var processed = 0;
        Exception failure = null;
        foreach (var goPayEvent in events)
        {
            //a type the plugin does not know asks for nothing (NOT-7); neither does an event that names no payment
            var completed = !_knownEventTypes.Contains(goPayEvent.Type, StringComparer.OrdinalIgnoreCase) || string.IsNullOrWhiteSpace(goPayEvent.GoPayPaymentId);

            //one status check per payment and run, however many events the payment has
            if (!completed && !checkedPayments.TryGetValue(goPayEvent.GoPayPaymentId, out completed))
            {
                try
                {
                    //a payment the shop does not know needs nothing (NOT-6); a refusal to act will not change by asking again
                    var result = await _synchronizer.SynchronizeAsync(goPayEvent.GoPayPaymentId, GoPayDefaults.SignalSource.EVENT_LOG);
                    completed = result is not null && result.Outcome != GoPaySyncOutcome.NotChecked;
                }
                catch (Exception exception)
                {
                    //the events of the other payments are still processed; the run fails at its end
                    failure ??= exception;
                }

                checkedPayments[goPayEvent.GoPayPaymentId] = completed;
            }

            if (!completed)
                continue;

            await _eventRecordService.MarkProcessedAsync(goPayEvent);
            processed++;
        }

        if (processed > 0)
            await _accountStateService.UpdateAsync(credentials.IsProduction, credentials.GoId, state => state.EventsProcessed += processed);

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    #endregion

    #region Methods

    /// <summary>
    /// Read the event log of every GoPay account that is active in a store or that a payment that is still open was created with.
    /// For each account the events since the stored cursor less <see cref="GoPayDefaults.EventLogCursorMargin"/> are read to the last page,
    /// the events not seen yet are stored and only then the cursor moves. After that every stored event that was not processed
    /// leads to one status check per payment; an event that could not be processed stays unprocessed for the next run.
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

        var checkedPayments = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<(string Message, Exception Exception)>();
        foreach (var credentials in await GetAccountsAsync(openPayments))
        {
            try
            {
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
                    await ProcessEventsAsync(credentials, checkedPayments);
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

        if (!failures.Any())
            return;

        //a schedule task that does not throw counts as successful
        throw new NopException(
            await _localeService.GetMerchantTextAsync("Plugins.Payments.GoPay.Events.RunFailed", 0, string.Join(" ", failures.Select(failure => failure.Message))),
            failures.Count == 1 ? failures[0].Exception : new AggregateException(failures.Select(failure => failure.Exception)));
    }

    #endregion
}

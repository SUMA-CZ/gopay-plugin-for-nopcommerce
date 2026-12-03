using System.Net;
using AwesomeAssertions;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Stores;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Logging;
using Nop.Services.Stores;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Events;

/// <summary>
/// One run of the event-log task: which accounts are read and from when, what is stored, when the cursor moves,
/// which events lead to a status check and which stay for the next run, and what a failure does
/// </summary>
[TestFixture]
public class EventServiceTests : EventsTest
{
    private const string PAID = "payments.paid";
    private const string CANCELED = "payments.canceled";
    private const string REFUND_SUCCEEDED = "refunds.succeeded";

    private static readonly TimeSpan _precision = TimeSpan.FromMilliseconds(1);

    private List<(string Code, GoPayAlertContext Context)> _alerts;
    private List<GoPayAlertContext> _unreadable;
    private Dictionary<string, List<EventDetails>> _events;
    private Dictionary<string, Exception> _readFailures;
    private List<string> _warnings;
    private List<(string AccountKey, DateTime OccurredAfterUtc, string Types)> _reads;
    private DateTime _now;

    [SetUp]
    public void SetUp()
    {
        _alerts = new List<(string, GoPayAlertContext)>();
        _unreadable = new List<GoPayAlertContext>();
        _events = new Dictionary<string, List<EventDetails>>();
        _readFailures = new Dictionary<string, Exception>();
        _warnings = new List<string>();
        _reads = new List<(string, DateTime, string)>();
        _now = new DateTime(DateTime.UtcNow.Ticks / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond, DateTimeKind.Utc);

        //two stores; the settings need no store rows
        var storeService = new Mock<IStoreService>();
        storeService.Setup(service => service.GetAllStoresAsync())
            .ReturnsAsync(new List<Store> { new() { Id = FIRST_STORE_ID }, new() { Id = SECOND_STORE_ID } });
        Context.Use(storeService.Object);

        //the texts are not installed in the test shop: a text is its name with its values
        Context.Mock<GoPayLocaleService>()
            .Setup(service => service.GetMerchantTextAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<object[]>()))
            .ReturnsAsync((string resourceName, int _, object[] arguments) => $"{resourceName}({string.Join("|", arguments)})");

        var logger = new Mock<ILogger>();
        logger.Setup(log => log.WarningAsync(It.IsAny<string>(), It.IsAny<Exception>(), null))
            .Callback((string message, Exception _, Nop.Core.Domain.Customers.Customer _) => _warnings.Add(message))
            .Returns(Task.CompletedTask);
        Context.Use(logger.Object);

        Context.Mock<GoPayAlertService>()
            .Setup(service => service.RaiseAsync(It.IsAny<string>(), It.IsAny<GoPayAlertContext>()))
            .Returns((string code, GoPayAlertContext context) =>
            {
                //every failed read is reported; the alert service decides when it has lasted long enough to alert
                if (code == GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE)
                    _unreadable.Add(context);
                else
                    _alerts.Add((code, context));

                return Task.CompletedTask;
            });
    }

    #region Helpers

    private static IRepository<GoPayEvent> Events => GetService<IRepository<GoPayEvent>>();

    /// <summary>
    /// Replace the GoPay client with a stub of the event log: each account has the events the test gave it, or fails
    /// </summary>
    private void UseEventLogStub()
    {
        Context.Mock<GoPayHttpClient>()
            .Setup(client => client.GetEventsAsync(It.IsAny<GoPayCredentials>(), It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns((GoPayCredentials credentials, DateTime occurredAfterUtc, string types) =>
            {
                _reads.Add((credentials.AccountKey, occurredAfterUtc, types));
                if (_readFailures.TryGetValue(credentials.AccountKey, out var failure))
                    return Task.FromException<IList<EventDetails>>(failure);

                //as GoPay: the events at or after the passed time, newest first
                IList<EventDetails> events = _events.GetValueOrDefault(credentials.AccountKey, new List<EventDetails>())
                    .Where(item => item.OccurredAt >= occurredAfterUtc)
                    .OrderByDescending(item => item.OccurredAt)
                    .ToList();

                return Task.FromResult(events);
            });
    }

    private async Task RunAsync()
    {
        //a run is a request of its own: nothing is kept from the run before
        await new GoPayTestContext(ServiceProvider)
            .Use(Get<IStoreService>())
            .Use(Get<GoPayLocaleService>())
            .Use(Get<GoPayAlertService>())
            .Use(Get<GoPayHttpClient>())
            .Use(Get<GoPaySynchronizer>())
            .Use(Get<ILogger>())
            .Get<GoPayEventService>()
            .ReadEventLogAsync();
    }

    private static string AccountKey(string goId = GO_ID, bool isProduction = false)
    {
        return GoPayCredentials.GetAccountKey(isProduction, goId);
    }

    private EventDetails AddEvent(string id, string type = PAID, int minutesAgo = 1, string paymentId = PAYMENT_ID, string refundId = null,
        string goId = GO_ID, bool isProduction = false)
    {
        var item = new EventDetails
        {
            Id = id,
            Type = type,
            OccurredAt = _now.AddMinutes(-minutesAgo),
            Data = new EventData { PaymentId = paymentId, RefundId = refundId }
        };

        if (!_events.TryGetValue(AccountKey(goId, isProduction), out var events))
            _events[AccountKey(goId, isProduction)] = events = new List<EventDetails>();
        events.Add(item);

        return item;
    }

    private async Task SetCursorAsync(DateTime cursorUtc, string goId = GO_ID, bool isProduction = false)
    {
        await Get<GoPayAccountStateService>().UpdateAsync(isProduction, goId, state => state.EventLogCursorUtc = cursorUtc);
    }

    private async Task<GoPayEvent> GetEventAsync(string eventId)
    {
        return await Events.Table.FirstOrDefaultAsync(goPayEvent => goPayEvent.EventId == eventId);
    }

    private async Task<GoPayEvent> InsertStoredEventAsync(string eventId, string type = PAID, string paymentId = PAYMENT_ID,
        GoPayEventSource source = GoPayEventSource.Webhook, string goId = GO_ID, TimeSpan? receivedAgo = null)
    {
        var goPayEvent = new GoPayEvent
        {
            EventId = eventId,
            Type = type,
            OccurredOnUtc = _now.AddMinutes(-30) - (receivedAgo ?? TimeSpan.Zero),
            GoPayPaymentId = paymentId,
            Source = source,
            GoId = goId,
            ReceivedOnUtc = DateTime.UtcNow - (receivedAgo ?? TimeSpan.Zero)
        };
        (await Get<GoPayEventRecordService>().TryInsertAsync(goPayEvent)).Should().BeTrue();

        return goPayEvent;
    }

    #endregion

    #region Reading and the cursor

    [Test]
    public async Task PagesAreReadToTheEndThenTheEventsAreStoredAndTheCursorMoves()
    {
        await SaveSettingsAsync(new GoPaySettings
        {
            UseProduction = true,
            ProductionGoId = ApiFixtures.GO_ID,
            ProductionClientId = ApiFixtures.CLIENT_ID,
            ProductionClientSecret = ApiFixtures.CLIENT_SECRET
        });
        await SetCursorAsync(new DateTime(2026, 7, 8, 12, 0, 0, DateTimeKind.Utc), ApiFixtures.GO_ID, true);
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("token"));
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("events-page-1"));
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("events-page-2"));

        await Get<GoPayEventService>().ReadEventLogAsync();

        Context.Http.Requests.Should().HaveCount(3, "the token, the first page and the page it points to");
        Context.Http.Requests[1].Uri.AbsolutePath.Should().EndWith($"/eshops/{ApiFixtures.GO_ID}/events");
        Context.Http.Requests[1].Uri.Query.Should().Contain("type=payments.*,refunds.*");
        Context.Http.Requests[2].Uri.Query.Should().Contain("prev_item=01ARZ3NDEKTSV4RRFFQ69G5FAU");

        var events = await Events.Table.OrderBy(goPayEvent => goPayEvent.OccurredOnUtc).ToListAsync();
        events.Select(goPayEvent => goPayEvent.EventId).Should().Equal(
            "01ARZ3NDEKTSV4RRFFQ69G5FAS", "01ARZ3NDEKTSV4RRFFQ69G5FAT", "01ARZ3NDEKTSV4RRFFQ69G5FAU", "01ARZ3NDEKTSV4RRFFQ69G5FAV");
        events.Should().OnlyContain(goPayEvent => goPayEvent.IsProduction && goPayEvent.GoId == ApiFixtures.GO_ID
            && goPayEvent.Source == GoPayEventSource.EventLog && goPayEvent.ProcessedOnUtc != null);

        var refund = events[2];
        refund.Type.Should().Be(REFUND_SUCCEEDED);
        refund.GoPayPaymentId.Should().Be("300000002");
        refund.GoPayRefundId.Should().Be("700000001");
        refund.OccurredOnUtc.Should().BeCloseTo(new DateTime(2026, 7, 8, 12, 3, 10, DateTimeKind.Utc), _precision);

        //payments.disputed is a type the plugin does not know: stored, marked as processed, no status check
        StatusChecks.Should().Equal(
            ("300000004", GoPayDefaults.SignalSource.EVENT_LOG),
            ("300000002", GoPayDefaults.SignalSource.EVENT_LOG),
            ("300000001", GoPayDefaults.SignalSource.EVENT_LOG));

        var accountState = await GetAccountStateAsync(ApiFixtures.GO_ID, true);
        accountState.EventLogCursorUtc.Should().BeCloseTo(new DateTime(2026, 7, 8, 12, 4, 39, 123, DateTimeKind.Utc), _precision, "the newest occurred_at");
        accountState.EventLogReadOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        accountState.EventLogSucceededOnUtc.Should().Be(accountState.EventLogReadOnUtc);
        accountState.EventLogError.Should().BeNull();
        accountState.EventsProcessed.Should().Be(4);
    }

    [Test]
    public async Task PageThatFailsLeavesTheCursorStoresNothingAndFailsTheRun()
    {
        var cursorUtc = new DateTime(2026, 7, 8, 12, 0, 0, DateTimeKind.Utc);
        await SaveSettingsAsync(new GoPaySettings
        {
            UseProduction = true,
            ProductionGoId = ApiFixtures.GO_ID,
            ProductionClientId = ApiFixtures.CLIENT_ID,
            ProductionClientSecret = ApiFixtures.CLIENT_SECRET
        });
        await SetCursorAsync(cursorUtc, ApiFixtures.GO_ID, true);
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("token"));
        Context.Http.Respond(HttpStatusCode.OK, ApiFixtures.Read("events-page-1"));
        Context.Http.Respond(HttpStatusCode.InternalServerError, ApiFixtures.Read("error-500"));

        var run = () => Get<GoPayEventService>().ReadEventLogAsync();

        (await run.Should().ThrowAsync<NopException>()).Which.InnerException.Should().BeOfType<GoPayApiException>();
        (await Events.Table.CountAsync()).Should().Be(0, "the events of the first page are not stored before the walk is complete");
        StatusChecks.Should().BeEmpty();

        var accountState = await GetAccountStateAsync(ApiFixtures.GO_ID, true);
        accountState.EventLogCursorUtc.Should().BeCloseTo(cursorUtc, _precision);
        accountState.EventLogReadOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        accountState.EventLogSucceededOnUtc.Should().BeNull();
        accountState.EventLogError.Should().Contain("Events.ReadFailed").And.Contain("HTTP 500");
    }

    [Test]
    public async Task EventsAreAskedForFromTheCursorLessTheMarginWithTheTypesThePluginActsOn()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await SetCursorAsync(_now.AddMinutes(-20));

        await RunAsync();

        var read = _reads.Should().ContainSingle().Which;
        read.AccountKey.Should().Be(AccountKey());
        read.OccurredAfterUtc.Should().BeCloseTo(_now.AddMinutes(-20) - GoPayDefaults.EventLogCursorMargin, _precision);
        read.Types.Should().Be("payments.*,refunds.*");
    }

    [Test]
    public async Task CursorStaysWhenNothingNewerCame()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await SetCursorAsync(_now.AddMinutes(-2));
        AddEvent("01A", minutesAgo: 4);

        await RunAsync();

        (await GetEventAsync("01A")).Should().NotBeNull("an event within the margin that was not seen yet is still stored");
        (await GetAccountStateAsync()).EventLogCursorUtc.Should().BeCloseTo(_now.AddMinutes(-2), _precision, "the cursor never moves back");
    }

    [Test]
    public async Task FirstRunStartsAtTheOldestOpenPaymentOfTheAccount()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await SaveSettingsAsync(NewSettings(OTHER_GO_ID), SECOND_STORE_ID);
        await InsertPaymentAsync("300000001", createdOnUtc: _now.AddHours(-3));
        await InsertPaymentAsync("300000002", createdOnUtc: _now.AddHours(-5));
        await InsertPaymentAsync("300000003", createdOnUtc: _now.AddHours(-9), state: GoPayDefaults.PaymentState.PAID);
        await InsertPaymentAsync("300000004", createdOnUtc: _now.AddHours(-7), goId: OTHER_GO_ID, storeId: SECOND_STORE_ID);

        await RunAsync();

        _reads.Single(read => read.AccountKey == AccountKey()).OccurredAfterUtc
            .Should().BeCloseTo(_now.AddHours(-5) - GoPayDefaults.EventLogCursorMargin, _precision);
        _reads.Single(read => read.AccountKey == AccountKey(OTHER_GO_ID)).OccurredAfterUtc
            .Should().BeCloseTo(_now.AddHours(-7) - GoPayDefaults.EventLogCursorMargin, _precision);
        (await GetAccountStateAsync()).EventLogCursorUtc.Should().BeCloseTo(_now.AddHours(-5), _precision,
            "without an event the next run goes on from where this one started");
    }

    [Test]
    public async Task FirstRunWithoutAnOpenPaymentStartsNow()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await InsertPaymentAsync(state: GoPayDefaults.PaymentState.TIMEOUTED, createdOnUtc: _now.AddDays(-2));

        await RunAsync();

        _reads.Should().ContainSingle().Which.OccurredAfterUtc
            .Should().BeCloseTo(DateTime.UtcNow - GoPayDefaults.EventLogCursorMargin, TimeSpan.FromMinutes(1));
        (await GetAccountStateAsync()).EventLogCursorUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Test]
    public async Task EventsOlderThanGoPayKeepsAreNotAskedFor()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await SetCursorAsync(_now.AddDays(-90));

        await RunAsync();

        _reads.Should().ContainSingle().Which.OccurredAfterUtc.Should().BeCloseTo(DateTime.UtcNow.AddDays(-30), TimeSpan.FromMinutes(1));
    }

    #endregion

    #region Accounts

    [Test]
    public async Task NothingIsReadWhileNothingIsConfigured()
    {
        UseEventLogStub();

        await RunAsync();

        _reads.Should().BeEmpty();
    }

    [Test]
    public async Task TwoStoresWithOneGoIdAreReadOnce()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(), FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(), SECOND_STORE_ID);
        AddEvent("01A");

        await RunAsync();

        _reads.Should().ContainSingle().Which.AccountKey.Should().Be(AccountKey());
        StatusChecks.Should().ContainSingle();
    }

    [Test]
    public async Task StoresWithDifferentGoIdsAreEachRead()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(), FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(OTHER_GO_ID), SECOND_STORE_ID);

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().BeEquivalentTo(AccountKey(), AccountKey(OTHER_GO_ID));
    }

    [Test]
    public async Task EnvironmentThatIsNotActiveIsReadOnlyWhileAPaymentOfItIsOpen()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(productionGoId: PRODUCTION_GO_ID, useProduction: true));
        await InsertPaymentAsync("300000001", state: GoPayDefaults.PaymentState.PAID);
        await InsertPaymentAsync("300000002", state: GoPayDefaults.PaymentState.CREATED, goId: "8999999999");

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().Equal(new[] { AccountKey(PRODUCTION_GO_ID, true) },
            "a paid payment needs nothing more; the credentials of the GoID 8999999999 are no longer stored");

        _reads.Clear();
        await InsertPaymentAsync("300000003", state: GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, createdOnUtc: _now.AddHours(-1));
        AddEvent("01A", paymentId: "300000003");

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().BeEquivalentTo(AccountKey(PRODUCTION_GO_ID, true), AccountKey());
        StatusChecks.Should().Equal(("300000003", GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).IsProduction.Should().BeFalse();
    }

    [Test]
    public async Task EnvironmentThatIsNotActiveIsReadWhileARefundOfItWaitsForGoPay()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(productionGoId: PRODUCTION_GO_ID, useProduction: true));
        var payment = await InsertPaymentAsync("300000001", state: GoPayDefaults.PaymentState.PAID);
        var refund = await Get<GoPayRefundRecordService>().GetOrInsertAsync(new GoPayRefund
        {
            GoPayRefundId = "3050000001",
            PaymentRecordId = payment.Id,
            GoPayPaymentId = payment.GoPayPaymentId,
            OrderId = payment.OrderId,
            AmountInMinorUnits = 10000,
            CurrencyCode = "CZK",
            State = GoPayDefaults.RefundState.REQUESTED,
            CreatedOnUtc = _now
        });

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().BeEquivalentTo(new[] { AccountKey(PRODUCTION_GO_ID, true), AccountKey() },
            "the event that settles the refund is still to come");

        _reads.Clear();
        refund.State = GoPayDefaults.RefundState.SUCCESS;
        refund.BookedOnUtc = _now;
        await Get<GoPayRefundRecordService>().UpdateAsync(refund);

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().Equal(AccountKey(PRODUCTION_GO_ID, true));
    }

    [Test]
    public async Task OneFailingAccountDoesNotStopTheOtherAndTheRunFailsAtItsEnd()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(), FIRST_STORE_ID);
        await SaveSettingsAsync(NewSettings(OTHER_GO_ID), SECOND_STORE_ID);
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 500", 500, "INTERNAL_SERVER_ERROR", "Something broke");
        AddEvent("01B", paymentId: "300000002", goId: OTHER_GO_ID);

        var run = RunAsync;

        var exception = (await run.Should().ThrowAsync<NopException>()).Which;
        exception.Message.Should().Contain(GO_ID).And.Contain("HTTP 500, INTERNAL_SERVER_ERROR, Something broke").And.NotContain(OTHER_GO_ID);
        exception.InnerException.Should().BeSameAs(_readFailures[AccountKey()]);

        _reads.Select(read => read.AccountKey).Should().Equal(AccountKey(), AccountKey(OTHER_GO_ID));
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull();
        StatusChecks.Should().Equal(("300000002", GoPayDefaults.SignalSource.EVENT_LOG));

        var failed = await GetAccountStateAsync();
        failed.EventLogCursorUtc.Should().BeNull();
        failed.EventLogSucceededOnUtc.Should().BeNull();
        failed.EventLogReadOnUtc.Should().NotBeNull();
        failed.EventLogError.Should().Contain("HTTP 500");
        _alerts.Should().BeEmpty();

        var other = await GetAccountStateAsync(OTHER_GO_ID);
        other.EventLogCursorUtc.Should().BeCloseTo(_now.AddMinutes(-1), _precision);
        other.EventLogSucceededOnUtc.Should().NotBeNull();
        other.EventLogError.Should().BeNull();
    }

    [Test]
    public async Task SuccessfulReadClearsTheErrorOfTheReadBefore()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        _readFailures[AccountKey()] = new GoPayApiException("GoPay did not answer in time");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();
        var failedOnUtc = (await GetAccountStateAsync()).EventLogReadOnUtc;
        _readFailures.Clear();
        await RunAsync();

        var accountState = await GetAccountStateAsync();
        accountState.EventLogError.Should().BeNull();
        accountState.EventLogSucceededOnUtc.Should().NotBeNull().And.BeOnOrAfter(failedOnUtc.Value);
    }

    [Test]
    public async Task RejectedCredentialsAreMarkedAndTheMerchantIsAlerted()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await InsertStoredEventAsync("01A");
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 401", 401, "UNAUTHORIZED", "Invalid credentials");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        var accountState = await GetAccountStateAsync();
        accountState.CredentialsAccepted.Should().BeFalse();
        accountState.CredentialsError.Should().Be("HTTP 401, UNAUTHORIZED, Invalid credentials");
        accountState.GrantedScopes.Should().Be(GoPayDefaults.Scopes);

        var alert = _alerts.Should().ContainSingle().Which;
        alert.Code.Should().Be(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        alert.Context.Message.Should().Contain("Events.CredentialsRejected").And.Contain(GO_ID);
        alert.Context.GoPayDetails.Should().Be("HTTP 401, UNAUTHORIZED, Invalid credentials");

        StatusChecks.Should().BeEmpty("a status check would be rejected the same way");
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task AlertAboutAnAccountOfOneStoreIsTheAlertOfThatStore()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings(testGoId: null));
        await SaveSettingsAsync(NewSettings(), SECOND_STORE_ID);
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 500", 500, "INTERNAL_SERVER_ERROR");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        _unreadable.Should().ContainSingle().Which.StoreId.Should().Be(SECOND_STORE_ID);

        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 401", 401, "UNAUTHORIZED", "Invalid credentials");
        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        _alerts.Should().ContainSingle().Which.Context.StoreId.Should().Be(SECOND_STORE_ID);
    }

    [Test]
    public async Task AlertAboutAnAccountOfSeveralStoresIsTheAlertOfNoStore()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 500", 500, "INTERNAL_SERVER_ERROR");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        _unreadable.Should().ContainSingle().Which.StoreId.Should().BeNull();
    }

    [Test]
    public async Task ReadingTheLogProvesCredentialsNobodyCouldAskAboutAndKeepsThePermissionsGrantedMeanwhile()
    {
        await SaveSettingsAsync(NewSettings());
        var accountStateService = Get<GoPayAccountStateService>();
        await accountStateService.SetCredentialsNotCheckedAsync(false, GO_ID, "GoPay did not answer");
        Context.Mock<GoPayHttpClient>()
            .Setup(client => client.GetEventsAsync(It.IsAny<GoPayCredentials>(), It.IsAny<DateTime>(), It.IsAny<string>()))
            .Returns(async () =>
            {
                //the client obtained an access token for the read and recorded what GoPay granted
                await accountStateService.UpdateAsync(false, GO_ID, state => state.GrantedScopes = GoPayDefaults.Scopes);

                return new List<EventDetails>();
            });

        await RunAsync();

        var accountState = await GetAccountStateAsync();
        accountState.CredentialsAccepted.Should().BeTrue();
        accountState.CredentialsCheckedOnUtc.Should().NotBeNull();
        accountState.CredentialsError.Should().BeNull();
        accountState.GrantedScopes.Should().Be(GoPayDefaults.Scopes);
    }

    [Test]
    public async Task AccountWithRejectedCredentialsIsLeftAloneUntilTheCredentialsAreAcceptedAgain()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await InsertStoredEventAsync("01A");
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 401", 401, "UNAUTHORIZED", "Invalid credentials");
        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>("the run that meets the rejection fails");
        _reads.Should().ContainSingle();
        _alerts.Should().ContainSingle();

        //the following runs: no request to GoPay, no alert, no failed run
        await RunAsync();
        await RunAsync();

        _reads.Should().ContainSingle("the event log of an account with rejected credentials is not asked for");
        _alerts.Should().ContainSingle("the merchant is alerted when the credentials stop being accepted, not with every run");
        StatusChecks.Should().BeEmpty();
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull("the event waits for working credentials");

        //the merchant saves the configuration page and GoPay accepts the credentials
        _readFailures.Clear();
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);

        await RunAsync();

        _reads.Should().HaveCount(2);
        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();

        //rejected once more: that is news again
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 401", 401, "UNAUTHORIZED", "Invalid credentials");
        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();
        _alerts.Should().HaveCount(2);
    }

    [Test]
    public async Task AccountWhoseCredentialsWereRejectedElsewhereIsNotReadAndNotAlertedAgain()
    {
        //payment creation or a status check met the rejection and alerted the merchant
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await SaveSettingsAsync(NewSettings(OTHER_GO_ID), SECOND_STORE_ID);
        (await Get<GoPayAccountStateService>().SetCredentialsRejectedAsync(false, GO_ID, "HTTP 401, UNAUTHORIZED")).Should().BeTrue();
        await InsertStoredEventAsync("01A");
        AddEvent("01B", paymentId: "300000002", goId: OTHER_GO_ID);

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().Equal(AccountKey(OTHER_GO_ID));
        _alerts.Should().BeEmpty();
        StatusChecks.Should().Equal(("300000002", GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull("the other account is read as ever");
    }

    [Test]
    public async Task StoredEventsWaitWhileGoPayDoesNotAnswer()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);
        await InsertStoredEventAsync("01A");
        _readFailures[AccountKey()] = new GoPayApiException("GoPay did not answer in time");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        StatusChecks.Should().BeEmpty();
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
        (await GetAccountStateAsync()).CredentialsAccepted.Should().BeTrue();
        _alerts.Should().BeEmpty();
    }

    [Test]
    public async Task EveryFailedReadIsReportedToTheAlertServiceAndASuccessfulOneEndsTheCause()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        var resolved = new List<(string Code, string Key)>();
        Moq.Mock.Get(Get<GoPayAlertService>())
            .Setup(service => service.ResolveAsync(It.IsAny<string>(), It.IsAny<int?>(), It.IsAny<string>()))
            .Callback((string code, int? _, string key) => resolved.Add((code, key)))
            .Returns(Task.CompletedTask);
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered HTTP 500", 500, "INTERNAL_SERVER_ERROR", "Something failed");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();
        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        _unreadable.Should().HaveCount(2);
        _unreadable.Should().OnlyContain(context => context.Key == AccountKey() && context.GoPayDetails.Contains("HTTP 500"));
        _unreadable[0].Message.Should().Contain("Plugins.Payments.GoPay.Events.Unreadable");
        resolved.Should().BeEmpty();
        _alerts.Should().BeEmpty();

        _readFailures.Clear();
        await RunAsync();

        resolved.Should().Equal((GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, AccountKey()));
        _unreadable.Should().HaveCount(2);
    }

    [Test]
    public async Task SuccessfulReadProvesCredentialsNobodyCouldAskGoPayAbout()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await Get<GoPayAccountStateService>().SetCredentialsNotCheckedAsync(false, GO_ID, "GoPay did not answer");

        await RunAsync();

        var state = await GetAccountStateAsync();
        state.CredentialsAccepted.Should().BeTrue("the event log of the GoID was read with them");
        state.CredentialsCheckedOnUtc.Should().NotBeNull();
        state.CredentialsError.Should().BeNull();
    }

    [Test]
    public async Task StoredEventsAreProcessedAlsoWhenOnlyTheEventLogIsRefused()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await InsertStoredEventAsync("01A");
        _readFailures[AccountKey()] = new GoPayApiException("GoPay answered 403", 403, "FORBIDDEN", "Missing scope event:read");

        await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>();

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
    }

    #endregion

    #region Processing

    [Test]
    public async Task SameEventReadAgainIsStoredAndProcessedOnce()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        AddEvent("01A", minutesAgo: 2);

        await RunAsync();
        var processedOnUtc = (await GetEventAsync("01A")).ProcessedOnUtc;
        await RunAsync();

        _reads.Should().HaveCount(2);
        _reads[1].OccurredAfterUtc.Should().BeCloseTo(_now.AddMinutes(-2) - GoPayDefaults.EventLogCursorMargin, _precision, "the second run reads the event again");
        (await Events.Table.CountAsync()).Should().Be(1);
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().Be(processedOnUtc);
        StatusChecks.Should().ContainSingle();
        (await GetAccountStateAsync()).EventsProcessed.Should().Be(1);
    }

    [Test]
    public async Task EventThatCameAsAWebhookIsNotStoredAgain()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        var stored = await InsertStoredEventAsync("01A");
        await Get<GoPayEventRecordService>().MarkProcessedAsync(stored);
        AddEvent("01A");

        await RunAsync();

        var goPayEvent = await Events.Table.SingleAsync();
        goPayEvent.Source.Should().Be(GoPayEventSource.Webhook);
        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task EventOfATypeThePluginDoesNotKnowIsMarkedAsProcessedWithoutAStatusCheck()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        AddEvent("01A", "payments.disputed");
        AddEvent("01B", "refunds.reversed", refundId: "700000001");

        await RunAsync();

        StatusChecks.Should().BeEmpty();
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01A")).Type.Should().Be("payments.disputed", "the type is kept as GoPay sent it");
    }

    [Test]
    public async Task EventOfAPaymentTheShopDoesNotKnowIsMarkedAsProcessed()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        Outcomes["300000999"] = GoPaySyncOutcome.UnknownPayment;
        AddEvent("01A", paymentId: "300000999");
        AddEvent("01B", paymentId: null);

        await RunAsync();

        StatusChecks.Should().Equal(("300000999", GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull("an event without a payment asks for nothing");
    }

    [Test]
    public async Task EventOfAPaymentThePluginRefusesToActOnIsMarkedAsProcessed()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        Outcomes[PAYMENT_ID] = GoPaySyncOutcome.Refused;
        AddEvent("01A");

        await RunAsync();

        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task PaymentIsCheckedOncePerRunHoweverManyEventsItHas()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        AddEvent("01A", PAID, minutesAgo: 4);
        AddEvent("01B", REFUND_SUCCEEDED, minutesAgo: 3, refundId: "700000001");
        AddEvent("01C", "refunds.failed", minutesAgo: 2, refundId: "700000002");
        AddEvent("01D", CANCELED, minutesAgo: 1, paymentId: "300000002");

        await RunAsync();

        StatusChecks.Should().Equal(
            (PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG),
            ("300000002", GoPayDefaults.SignalSource.EVENT_LOG));
        (await Events.Table.CountAsync(goPayEvent => goPayEvent.ProcessedOnUtc != null)).Should().Be(4);
        (await GetAccountStateAsync()).EventsProcessed.Should().Be(4);
    }

    [Test]
    public async Task EventWhosePaymentCouldNotBeCheckedStaysAndTheNextRunTriesAgain()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        Outcomes[PAYMENT_ID] = GoPaySyncOutcome.NotChecked;
        AddEvent("01A", minutesAgo: 3);
        AddEvent("01B", REFUND_SUCCEEDED, minutesAgo: 2, refundId: "700000001");
        AddEvent("01C", minutesAgo: 1, paymentId: "300000002");

        await RunAsync();

        StatusChecks.Should().HaveCount(2, "the payment that could not be checked is not asked about again for its second event");
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().BeNull();
        (await GetEventAsync("01C")).ProcessedOnUtc.Should().NotBeNull();
        var accountState = await GetAccountStateAsync();
        accountState.EventLogCursorUtc.Should().BeCloseTo(_now.AddMinutes(-1), _precision, "the events are stored, so the cursor moves");
        accountState.EventLogError.Should().BeNull();
        accountState.EventsProcessed.Should().Be(1);

        //GoPay can be asked again; the event log has nothing new
        Outcomes.Clear();
        StatusChecks.Clear();
        _events.Clear();

        await RunAsync();

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull();
        (await GetAccountStateAsync()).EventsProcessed.Should().Be(3);
    }

    [Test]
    public async Task StoredEventThatWasNotProcessedIsProcessedByTheRun()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await InsertStoredEventAsync("01A");

        await RunAsync();

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task StoredEventOfAnAccountThatIsNoLongerReadIsStillProcessed()
    {
        //the credentials of its account were taken out of the configuration: nobody reads that event log any more,
        //but the event must not stay in the queue for ever
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        await InsertStoredEventAsync("01A");
        await InsertStoredEventAsync("01B", paymentId: "300000002", goId: "8999999999");

        await RunAsync();

        _reads.Select(read => read.AccountKey).Should().Equal(AccountKey());
        StatusChecks.Should().BeEquivalentTo(new[]
        {
            (PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG),
            ("300000002", GoPayDefaults.SignalSource.EVENT_LOG)
        });
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull();
        (await GetAccountStateAsync("8999999999")).EventsProcessed.Should().Be(1);
    }

    [TestCase(GoPaySyncFailure.PaymentNotFound)]
    [TestCase(GoPaySyncFailure.CredentialsMissing)]
    public async Task EventWhosePaymentCanNeverBeCheckedIsGivenUpAfterADayWithOneLogEntry(GoPaySyncFailure failure)
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        CannotBeChecked(PAYMENT_ID, failure);
        CannotBeChecked("300000002", failure);
        await InsertStoredEventAsync("01A", receivedAgo: GoPayDefaults.UnprocessableEventAge + TimeSpan.FromMinutes(1));
        await InsertStoredEventAsync("01B", paymentId: "300000002", receivedAgo: GoPayDefaults.UnprocessableEventAge - TimeSpan.FromMinutes(1));

        await RunAsync();

        //the old one is given up, the young one is tried again by the next run
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().BeNull();
        var warning = _warnings.Should().ContainSingle().Subject;
        warning.Should().StartWith("[GoPay] Plugins.Payments.GoPay.Events.GivenUp(01A|payments.paid|300000001|")
            .And.Contain($"The check of {PAYMENT_ID} ended with {failure}.");
        (await GetAccountStateAsync()).EventsProcessed.Should().Be(1);

        StatusChecks.Clear();
        await RunAsync();
        await RunAsync();

        StatusChecks.Should().Equal(("300000002", GoPayDefaults.SignalSource.EVENT_LOG), ("300000002", GoPayDefaults.SignalSource.EVENT_LOG));
        _warnings.Should().ContainSingle("an event is given up once");
    }

    [TestCase(GoPaySyncFailure.EffectInProgress)]
    [TestCase(GoPaySyncFailure.NoAnswer)]
    [TestCase(GoPaySyncFailure.GoPayError)]
    [TestCase(GoPaySyncFailure.CredentialsRejected)]
    [TestCase(GoPaySyncFailure.Error)]
    public async Task EventWhosePaymentCanBeCheckedLaterIsNeverGivenUp(GoPaySyncFailure failure)
    {
        //among them: GoPay reports the payment as paid and another request holds the right to mark the order as paid
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        CannotBeChecked(PAYMENT_ID, failure);
        await InsertStoredEventAsync("01A", receivedAgo: TimeSpan.FromDays(20));

        await RunAsync();

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG));
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
        _warnings.Should().BeEmpty();

        //the check can be made: the event is processed by the next run
        Outcomes.Clear();
        Failures.Clear();

        await RunAsync();

        (await GetEventAsync("01A")).ProcessedOnUtc.Should().NotBeNull();
    }

    [Test]
    public void TypesThatLeadToAStatusCheckAreTheOnesOfTheDefaults()
    {
        GoPayDefaults.EventType.Checked.Should().BeEquivalentTo("payments.paid", "payments.canceled", "payments.timeouted", "refunds.succeeded", "refunds.failed");
    }

    [Test]
    public async Task StatusCheckThatThrowsLeavesItsEventsAndFailsTheRunAfterTheOtherEvents()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        AddEvent("01A", minutesAgo: 2);
        AddEvent("01B", minutesAgo: 1, paymentId: "300000002");
        var failure = new InvalidOperationException("the status check broke");
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(PAYMENT_ID, It.IsAny<string>())).ThrowsAsync(failure);

        var exception = (await ((Func<Task>)RunAsync).Should().ThrowAsync<NopException>()).Which;

        exception.InnerException.Should().BeSameAs(failure);
        exception.Message.Should().Contain("Events.AccountFailed").And.Contain("the status check broke");
        (await GetEventAsync("01A")).ProcessedOnUtc.Should().BeNull();
        (await GetEventAsync("01B")).ProcessedOnUtc.Should().NotBeNull();
        (await GetAccountStateAsync()).EventLogError.Should().Contain("the status check broke");
    }

    [Test]
    public async Task EventWithoutAnIdentifierIsLeftOut()
    {
        UseEventLogStub();
        await SaveSettingsAsync(NewSettings());
        AddEvent(null, minutesAgo: 1);
        AddEvent("01A", minutesAgo: 2);

        await RunAsync();

        (await Events.Table.SingleAsync()).EventId.Should().Be("01A");
    }

    #endregion
}

using System.Text;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Nop.Core;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Events;
using Nop.Services.Logging;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Webhooks;

/// <summary>
/// GoPay's webhooks (NOT-4, NOT-5): a signed event is stored and leads to the status check; one that fails the signature
/// check is ignored and logged. GoPay is answered 200 once the event is stored
/// </summary>
[TestFixture]
public class WebhookTests : EventsTest
{
    private const string EVENT_ID = "01ARZ3NDEKTSV4RRFFQ69G5FAV";

    private WebhookSigner _signer;
    private List<SigningKey> _publishedKeys;
    private List<string> _keyRequests;
    private List<string> _warnings;
    private Mock<GoPayHttpClient> _client;

    [SetUp]
    public async Task SetUpAsync()
    {
        _signer = new WebhookSigner();
        _publishedKeys = [_signer.PublicKey];
        _keyRequests = new List<string>();
        _warnings = new List<string>();

        _client = Context.Mock<GoPayHttpClient>();
        _client.Setup(client => client.GetWebhookKeysAsync(It.IsAny<GoPayCredentials>()))
            .ReturnsAsync((GoPayCredentials credentials) =>
            {
                _keyRequests.Add(credentials.AccountKey);

                return _publishedKeys.ToList();
            });

        var logger = new Mock<ILogger>();
        logger.Setup(service => service.WarningAsync(It.IsAny<string>(), It.IsAny<Exception>(), null))
            .Callback((string message, Exception _, Nop.Core.Domain.Customers.Customer _) => _warnings.Add(message))
            .Returns(Task.CompletedTask);
        Context.Use(logger.Object);
        Context.Use(new Mock<IWorkContext>().Object);

        await SaveSettingsAsync(NewSettings());
    }

    [TearDown]
    public void TearDown()
    {
        _signer.Dispose();
    }

    private static IRepository<GoPayEvent> Events => GetService<IRepository<GoPayEvent>>();

    private static string Body(string eventId = EVENT_ID, string type = "payments.paid", string paymentId = PAYMENT_ID, string refundId = null)
    {
        var data = refundId is null ? $"{{\"payment_id\":\"{paymentId}\"}}" : $"{{\"payment_id\":\"{paymentId}\",\"refund_id\":\"{refundId}\"}}";

        return $"{{\"id\":\"{eventId}\",\"type\":\"{type}\",\"occurred_at\":\"2026-12-01T12:04:39.123Z\",\"data\":{data}}}";
    }

    private async Task<(int StatusCode, GoPayCredentials Account, string Reason)> ReceiveAsync(string body, string signature = null, bool sign = true)
    {
        return await Get<GoPayWebhookService>().ReceiveAsync(Encoding.UTF8.GetBytes(body), signature ?? (sign ? _signer.Sign(body) : null));
    }

    #region Accepted

    [Test]
    public async Task SignedEventIsStoredAndItsPaymentIsChecked()
    {
        await InsertPaymentAsync();

        var (statusCode, account, _) = await ReceiveAsync(Body());

        statusCode.Should().Be(200);
        account.GoId.Should().Be(GO_ID);
        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.WEBHOOK));
        var stored = await Events.Table.SingleAsync();
        stored.EventId.Should().Be(EVENT_ID);
        stored.Type.Should().Be("payments.paid");
        stored.Source.Should().Be(GoPayEventSource.Webhook);
        stored.GoPayPaymentId.Should().Be(PAYMENT_ID);
        stored.GoId.Should().Be(GO_ID);
        stored.IsProduction.Should().BeFalse();
        stored.OccurredOnUtc.Should().Be(new DateTime(2026, 12, 1, 12, 4, 39, 123, DateTimeKind.Utc));
        stored.ProcessedOnUtc.Should().NotBeNull();
        (await GetAccountStateAsync()).LastWebhookOnUtc.Should().NotBeNull();
        (await GetAccountStateAsync()).LastRefusedWebhookOnUtc.Should().BeNull();
    }

    [Test]
    public async Task SameEventTwiceIsStoredAndCheckedOnce()
    {
        await InsertPaymentAsync();

        await ReceiveAsync(Body());
        var (statusCode, _, _) = await ReceiveAsync(Body());

        statusCode.Should().Be(200, "GoPay delivers at least once; a repeat is acknowledged");
        (await Events.Table.CountAsync()).Should().Be(1);
        StatusChecks.Should().ContainSingle();
    }

    [Test]
    public async Task EventThatCameFromTheEventLogBeforeIsNotCheckedAgain()
    {
        await InsertPaymentAsync();
        await Get<GoPayEventRecordService>().TryInsertAsync(new GoPayEvent
        {
            EventId = EVENT_ID,
            Type = "payments.paid",
            OccurredOnUtc = DateTime.UtcNow,
            GoPayPaymentId = PAYMENT_ID,
            Source = GoPayEventSource.EventLog,
            GoId = GO_ID,
            ProcessedOnUtc = DateTime.UtcNow
        });

        (await ReceiveAsync(Body())).StatusCode.Should().Be(200);

        StatusChecks.Should().BeEmpty();
        (await Events.Table.SingleAsync()).Source.Should().Be(GoPayEventSource.EventLog);
    }

    [Test]
    public async Task EventWhosePaymentCouldNotBeCheckedIsAcknowledgedAndStaysForTheEventLogTask()
    {
        await InsertPaymentAsync();
        CannotBeChecked(PAYMENT_ID, GoPaySyncFailure.NoAnswer);

        var (statusCode, _, _) = await ReceiveAsync(Body());

        statusCode.Should().Be(200, "the event is stored safely, so GoPay need not send it again");
        (await Events.Table.SingleAsync()).ProcessedOnUtc.Should().BeNull();

        //the task that reads the event log processes what is stored
        Outcomes.Clear();
        Failures.Clear();
        var events = Get<GoPayEventRecordService>();
        (await events.GetUnprocessedAsync()).Should().ContainSingle().Which.EventId.Should().Be(EVENT_ID);
    }

    [Test]
    public async Task RefundEventKeepsTheRefundIdentifier()
    {
        await InsertPaymentAsync(state: GoPayDefaults.PaymentState.PAID);

        await ReceiveAsync(Body(type: "refunds.succeeded", refundId: "3050123456"));

        (await Events.Table.SingleAsync()).GoPayRefundId.Should().Be("3050123456");
        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.WEBHOOK));
    }

    [Test]
    public async Task EventOfATypeThePluginDoesNotKnowIsStoredAndAsksForNothing()
    {
        await InsertPaymentAsync();

        var (statusCode, _, _) = await ReceiveAsync(Body(type: "cards.updated"));

        statusCode.Should().Be(200);
        StatusChecks.Should().BeEmpty();
        (await Events.Table.SingleAsync()).ProcessedOnUtc.Should().NotBeNull();
    }

    [Test]
    public async Task EventOfAPaymentTheShopDoesNotKnowIsCheckedWithTheKeysOfTheConfiguredAccountsAndChangesNothing()
    {
        Outcomes["399999999"] = GoPaySyncOutcome.UnknownPayment;

        var (statusCode, account, _) = await ReceiveAsync(Body(paymentId: "399999999"));

        statusCode.Should().Be(200);
        account.GoId.Should().Be(GO_ID);
        (await Events.Table.SingleAsync()).ProcessedOnUtc.Should().NotBeNull();
    }

    #endregion

    #region Refused

    [Test]
    public async Task WebhookWithoutASignatureIsIgnoredAndLogged()
    {
        await InsertPaymentAsync();

        var (statusCode, account, reason) = await ReceiveAsync(Body(), sign: false);

        statusCode.Should().Be(401);
        account.Should().BeNull();
        reason.Should().Be("the header X-GoPay-Signature is missing");
        (await Events.Table.CountAsync()).Should().Be(0, "nothing of an unsigned request is stored");
        StatusChecks.Should().BeEmpty();
        _keyRequests.Should().BeEmpty("GoPay is not asked for keys on behalf of a request without a signature");
        _warnings.Should().ContainSingle().Which.Should().Contain("A webhook was refused and ignored").And.Contain(reason);
        var state = await GetAccountStateAsync();
        state.LastRefusedWebhookOnUtc.Should().NotBeNull();
        state.LastRefusedWebhookReason.Should().Be(reason);
        state.LastWebhookOnUtc.Should().BeNull();
    }

    [Test]
    public async Task WebhookWhoseBodyWasChangedIsIgnoredAndLogged()
    {
        await InsertPaymentAsync();
        var signature = _signer.Sign(Body());

        var (statusCode, _, reason) = await ReceiveAsync(Body(paymentId: "300000002"), signature);

        statusCode.Should().Be(401);
        reason.Should().Be("the signature does not match the body");
        (await Events.Table.CountAsync()).Should().Be(0);
        StatusChecks.Should().BeEmpty();
    }

    [TestCase("HS256")]
    [TestCase("none")]
    public async Task WebhookSignedWithAnotherAlgorithmIsIgnored(string algorithm)
    {
        await InsertPaymentAsync();
        var body = Body();

        var (statusCode, _, _) = await ReceiveAsync(body, _signer.Sign(body, algorithm));

        statusCode.Should().Be(401);
        (await Events.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task WebhookSignedByAStrangerIsIgnoredAndTheKeysAreNotAskedForWithEveryAttempt()
    {
        await InsertPaymentAsync();
        using var stranger = new WebhookSigner("sign-1999-01");
        var body = Body();

        (await ReceiveAsync(body, stranger.Sign(body))).StatusCode.Should().Be(401);
        (await ReceiveAsync(body, stranger.Sign(body))).StatusCode.Should().Be(401);
        (await ReceiveAsync(body, stranger.Sign(body))).StatusCode.Should().Be(401);

        _keyRequests.Should().ContainSingle("an unknown key makes the plugin ask GoPay once a minute at most");
        (await Events.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task SignedBodyThatIsNotAnEventIsRefusedAsABadRequest()
    {
        var (statusCode, account, _) = await ReceiveAsync("{\"hello\":\"world\"}");

        statusCode.Should().Be(400);
        account.Should().NotBeNull();
        (await Events.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task WithoutAConfiguredAccountNothingCanBeChecked()
    {
        await SaveSettingsAsync(NewSettings(testGoId: null));

        var (statusCode, _, reason) = await ReceiveAsync(Body());

        statusCode.Should().Be(401);
        reason.Should().Be("no GoPay account is configured whose keys could check the signature");
    }

    [Test]
    public async Task RefusedWebhookIsRecordedOnceAMinute()
    {
        //anybody can send one: every one is logged, the row of the account is not written without end
        await InsertPaymentAsync();
        await ReceiveAsync(Body(), sign: false);
        var recorded = (await GetAccountStateAsync()).LastRefusedWebhookOnUtc;

        await ReceiveAsync(Body(), "abc..def");

        (await GetAccountStateAsync()).LastRefusedWebhookOnUtc.Should().Be(recorded);
        _warnings.Should().HaveCount(2);

        await Get<GoPayAccountStateService>().UpdateAsync(false, GO_ID, state => state.LastRefusedWebhookOnUtc = DateTime.UtcNow - GoPayDefaults.WebhookRefusalInterval - TimeSpan.FromSeconds(1));
        await ReceiveAsync(Body(), "abc..def");

        (await GetAccountStateAsync()).LastRefusedWebhookReason.Should().Be("the protected header of the signature cannot be read");
    }

    [Test]
    public async Task EventAboutAPaymentThatNamesNoneIsLeftToTheEventLog()
    {
        //the event log has the same event under the same identifier; what is stored once is not stored from there again
        var body = Body().Replace("\"payment_id\"", "\"payment\"");

        var (statusCode, account, reason) = await ReceiveAsync(body);

        statusCode.Should().Be(200, "sending it again would not change it");
        account.Should().NotBeNull();
        reason.Should().Contain(EVENT_ID);
        (await Events.Table.CountAsync()).Should().Be(0);
        _warnings.Should().ContainSingle().Which.Should().StartWith("[GoPay] ").And.Contain(EVENT_ID);
    }

    [Test]
    public async Task EventThatCannotBeStoredAsksGoPayToSendItAgain()
    {
        await InsertPaymentAsync();
        Context.Mock<GoPayEventRecordService>().Setup(service => service.TryInsertAsync(It.IsAny<GoPayEvent>())).ThrowsAsync(new InvalidOperationException("the database is away"));

        var (statusCode, _, _) = await ReceiveAsync(Body());

        statusCode.Should().Be(500);
        StatusChecks.Should().BeEmpty();
    }

    #endregion

    #region Keys

    [Test]
    public async Task KeysAreFetchedOnceAndReusedForLaterWebhooks()
    {
        await InsertPaymentAsync();

        await ReceiveAsync(Body("01A"));
        await ReceiveAsync(Body("01B"));
        await ReceiveAsync(Body("01C"));

        _keyRequests.Should().ContainSingle();
        (await Events.Table.CountAsync()).Should().Be(3);
    }

    [Test]
    public async Task RotatedKeyIsFetchedWhenASignatureNamesIt()
    {
        await InsertPaymentAsync();
        await ReceiveAsync(Body("01A"));

        //GoPay rotates: a new key is published, and the keys the plugin holds were fetched a while ago
        using var rotated = new WebhookSigner("sign-2026-12");
        _publishedKeys.Add(rotated.PublicKey);
        var cache = Get<GoPayWebhookKeyCache>();
        var accountKey = GoPayCredentials.GetAccountKey(false, GO_ID);
        cache.Set(accountKey, cache.Get(accountKey).Keys, DateTime.UtcNow.AddMinutes(-2));
        var body = Body("01B");

        var (statusCode, _, _) = await ReceiveAsync(body, rotated.Sign(body));

        statusCode.Should().Be(200);
        _keyRequests.Should().HaveCount(2);
        cache.Get(accountKey).Keys.Select(key => key.KeyId).Should().Equal("sign-2026-02", "sign-2026-12");
    }

    [Test]
    public async Task KeysHeldAlreadyStayWhenNewOnesCannotBeFetched()
    {
        //anybody can send a webhook that names an unknown key, also while GoPay does not answer
        await InsertPaymentAsync();
        await ReceiveAsync(Body("01A"));
        var cache = Get<GoPayWebhookKeyCache>();
        var accountKey = GoPayCredentials.GetAccountKey(false, GO_ID);
        cache.Set(accountKey, cache.Get(accountKey).Keys, DateTime.UtcNow.AddMinutes(-2));
        _client.Setup(client => client.GetWebhookKeysAsync(It.IsAny<GoPayCredentials>())).ThrowsAsync(new GoPayApiException("GoPay did not answer"));
        using var stranger = new WebhookSigner("sign-1999-01");
        (await ReceiveAsync(Body("01B"), stranger.Sign(Body("01B")))).StatusCode.Should().Be(401);

        var (statusCode, _, _) = await ReceiveAsync(Body("01C"));

        statusCode.Should().Be(200);
    }

    [Test]
    public async Task WebhooksThatArriveTogetherMakeOneRequestForTheKeys()
    {
        await InsertPaymentAsync();
        var requests = 0;
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<IList<SigningKey>>(TaskCreationOptions.RunContinuationsAsynchronously);
        _client.Setup(client => client.GetWebhookKeysAsync(It.IsAny<GoPayCredentials>())).Returns(() =>
        {
            requests++;
            asked.TrySetResult();

            return answer.Task;
        });
        var service = Get<GoPayWebhookService>();
        var keyCache = Get<GoPayWebhookKeyCache>();
        var accountKey = GoPayCredentials.GetAccountKey(false, GO_ID);

        //the first one asks GoPay and holds the lock; the second one waits for it
        var first = service.ReceiveAsync(Encoding.UTF8.GetBytes(Body("01A")), _signer.Sign(Body("01A")));
        await asked.Task;
        var waiting = keyCache.LockAsync(accountKey, TimeSpan.FromSeconds(30));
        waiting.IsCompleted.Should().BeFalse("the keys are being fetched");
        answer.SetResult(_publishedKeys.ToList());
        (await first).StatusCode.Should().Be(200);
        (await waiting).Dispose();

        (await service.ReceiveAsync(Encoding.UTF8.GetBytes(Body("01B")), _signer.Sign(Body("01B")))).StatusCode.Should().Be(200);
        requests.Should().Be(1);
    }

    [Test]
    public async Task KeysThatCannotBeFetchedRefuseTheWebhookSoThatGoPaySendsItAgain()
    {
        await InsertPaymentAsync();
        _client.Setup(client => client.GetWebhookKeysAsync(It.IsAny<GoPayCredentials>())).ThrowsAsync(new GoPayApiException("GoPay did not answer"));

        var (statusCode, _, _) = await ReceiveAsync(Body());

        statusCode.Should().Be(401);
        (await Events.Table.CountAsync()).Should().Be(0);
    }

    #endregion

    #region Endpoint

    private async Task<(int StatusCode, DefaultHttpContext HttpContext)> PostAsync(byte[] body, string signature)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Post;
        httpContext.Request.Path = $"/{GoPayDefaults.WebhookPath}";
        httpContext.Request.Body = new MemoryStream(body);
        if (signature is not null)
            httpContext.Request.Headers[GoPayDefaults.WebhookSignatureHeader] = signature;
        var controller = Context.Create<GoPayNotificationController>();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext };

        var result = await controller.Webhook();

        return (result.Should().BeAssignableTo<StatusCodeResult>().Which.StatusCode, httpContext);
    }

    [Test]
    public async Task EndpointChecksTheExactBytesItReceivedAndRecordsTheExchange()
    {
        await InsertPaymentAsync();

        //a body as GoPay could send it, with spaces and a new line a parser would not keep
        var body = Encoding.UTF8.GetBytes(Body().Replace(",", ",\n  "));
        var (statusCode, _) = await PostAsync(body, _signer.Sign(body));

        statusCode.Should().Be(200);
        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.WEBHOOK));
        var exchange = await GetService<IRepository<GoPayExchange>>().Table.SingleAsync();
        exchange.Direction.Should().Be(GoPayExchangeDirection.Webhook);
        exchange.Method.Should().Be("POST");
        exchange.Path.Should().Be("/Plugins/GoPay/Webhook");
        exchange.StatusCode.Should().Be(200);
        exchange.GoId.Should().Be(GO_ID);
        exchange.RequestContent.Should().BeNull("the debug log is off");
    }

    [Test]
    public async Task EndpointAnswers401ToABadSignatureAndRecordsNothing()
    {
        await InsertPaymentAsync();

        var (statusCode, _) = await PostAsync(Encoding.UTF8.GetBytes(Body()), "abc..def");

        statusCode.Should().Be(401);
        (await Events.Table.CountAsync()).Should().Be(0);
        (await GetService<IRepository<GoPayExchange>>().Table.CountAsync()).Should().Be(0, "anybody can send such a request");
    }

    [Test]
    public async Task EndpointRefusesABodyThatIsTooLargeToBeAnEvent()
    {
        var (statusCode, _) = await PostAsync(new byte[GoPayDefaults.WebhookBodyLimit + 1], "abc..def");

        statusCode.Should().Be(400);
        _keyRequests.Should().BeEmpty();
    }

    [Test]
    public async Task EndpointRecordsTheBodyWhileTheDebugLogIsOn()
    {
        await SaveSettingsAsync(NewSettings(debugLog: true));
        await InsertPaymentAsync();
        var body = Encoding.UTF8.GetBytes(Body());

        await PostAsync(body, _signer.Sign(body));

        (await GetService<IRepository<GoPayExchange>>().Table.SingleAsync()).RequestContent.Should().Contain(EVENT_ID);
    }

    [Test]
    public void WebhookAddressIsTheOneTheMerchantSendsToGoPay()
    {
        GoPayDefaults.WebhookPath.Should().Be("Plugins/GoPay/Webhook");
        File.ReadAllText(Path.Combine(Infrastructure.PluginSource.Directory, "Infrastructure", "RouteProvider.cs"))
            .Should().Contain("pattern: GoPayDefaults.WebhookPath").And.Contain("action = \"Webhook\"");
    }

    #endregion
}

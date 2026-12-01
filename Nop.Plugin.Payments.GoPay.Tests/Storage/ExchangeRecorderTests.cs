using System.Linq.Expressions;
using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Customers;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Logging;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// The record of the exchanges with GoPay: one row per request or received notification, the content only while
/// the debug log is on, nothing unredacted, never an exception into the payment flow, and pruning by the limits
/// </summary>
[TestFixture]
public class ExchangeRecorderTests : GoPayTest
{
    private const string SECRET = "s3cr3t-value";

    private Mock<ILogger> _logger;

    /// <summary>
    /// The recorder with a redaction the test controls; what GoPayRedactor itself does is tested with the client
    /// </summary>
    private class TestRecorder : GoPayExchangeRecorder
    {
        public TestRecorder(GoPayAccountStateService accountStateService, ILogger logger, IRepository<GoPayExchange> exchangeRepository)
            : base(accountStateService, logger, exchangeRepository)
        {
        }

        public List<string> Redacted { get; } = new();

        public bool RedactionFails { get; set; }

        protected override string Redact(string content)
        {
            Redacted.Add(content);
            if (RedactionFails)
                throw new InvalidOperationException("cannot redact");

            return content.Replace(SECRET, "***");
        }
    }

    [SetUp]
    public void SetUp()
    {
        _logger = new Mock<ILogger>();
    }

    private static IRepository<GoPayExchange> Exchanges => GetService<IRepository<GoPayExchange>>();

    private TestRecorder NewRecorder(IRepository<GoPayExchange> exchangeRepository = null, GoPayAccountStateService accountStateService = null)
    {
        return new TestRecorder(accountStateService ?? Get<GoPayAccountStateService>(), _logger.Object, exchangeRepository ?? Exchanges);
    }

    private static GoPayExchangeRecord NewRecord(bool recordContent)
    {
        return new GoPayExchangeRecord
        {
            CreatedOnUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
            Direction = GoPayExchangeDirection.Request,
            IsProduction = true,
            GoId = "8123456789",
            Method = "POST",
            Path = "/payments",
            StatusCode = 409,
            DurationMilliseconds = 123,
            OrderId = 42,
            GoPayPaymentId = "300000001",
            Error = $"{{\"error\":\"CONFLICT\",\"detail\":\"{SECRET}\"}}",
            RequestContent = $"{{\"amount\":10000,\"client_secret\":\"{SECRET}\"}}",
            ResponseContent = $"{{\"id\":\"300000001\",\"payment_secret\":\"{SECRET}\"}}",
            RecordContent = recordContent
        };
    }

    private static GoPayExchange NewExchange(TimeSpan age, bool withContent = false)
    {
        return new GoPayExchange
        {
            CreatedOnUtc = DateTime.UtcNow - age,
            Direction = GoPayExchangeDirection.Request,
            GoId = "8123456789",
            Method = "GET",
            Path = "/payments/300000001",
            StatusCode = 200,
            RequestContent = withContent ? "request" : null,
            ResponseContent = withContent ? "response" : null
        };
    }

    private void VerifyLoggedOnce(string messageStart)
    {
        _logger.Verify(logger => logger.ErrorAsync(It.Is<string>(message => message.StartsWith($"{GoPayDefaults.LogPrefix}: {messageStart}")),
            It.IsAny<Exception>(), It.IsAny<Customer>()), Times.Once);
    }

    #region Recording

    [Test]
    public async Task NoContentIsStoredWhileTheDebugLogIsOff()
    {
        var recorder = NewRecorder();

        await recorder.RecordAsync(NewRecord(recordContent: false));

        var stored = await Exchanges.Table.SingleAsync();
        stored.RequestContent.Should().BeNull();
        stored.ResponseContent.Should().BeNull();
        stored.CreatedOnUtc.Should().Be(new DateTime(2026, 12, 1, 10, 0, 0));
        stored.Direction.Should().Be(GoPayExchangeDirection.Request);
        stored.IsProduction.Should().BeTrue();
        stored.GoId.Should().Be("8123456789");
        stored.Method.Should().Be("POST");
        stored.Path.Should().Be("/payments");
        stored.StatusCode.Should().Be(409);
        stored.DurationMilliseconds.Should().Be(123);
        stored.OrderId.Should().Be(42);
        stored.GoPayPaymentId.Should().Be("300000001");
        stored.Error.Should().Be("{\"error\":\"CONFLICT\",\"detail\":\"***\"}", "GoPay's error answer is always kept, redacted");
        recorder.Redacted.Should().ContainSingle("the content does not even reach the redaction while the debug log is off");
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ContentIsStoredRedactedWhileTheDebugLogIsOn()
    {
        await NewRecorder().RecordAsync(NewRecord(recordContent: true));

        var stored = await Exchanges.Table.SingleAsync();
        stored.RequestContent.Should().Be("{\"amount\":10000,\"client_secret\":\"***\"}");
        stored.ResponseContent.Should().Be("{\"id\":\"300000001\",\"payment_secret\":\"***\"}");
        stored.Error.Should().Be("{\"error\":\"CONFLICT\",\"detail\":\"***\"}");
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ExchangeWithoutAnAnswerAndReceivedNotificationAreStored()
    {
        var recorder = NewRecorder();

        await recorder.RecordAsync(new GoPayExchangeRecord
        {
            Direction = GoPayExchangeDirection.Request,
            GoId = "8123456789",
            Method = "GET",
            Path = "/payments/300000001",
            StatusCode = null,
            DurationMilliseconds = 10000,
            Error = "The request timed out",
            RequestContent = string.Empty,
            RecordContent = true
        });
        await recorder.RecordAsync(new GoPayExchangeRecord
        {
            CreatedOnUtc = default,
            Direction = GoPayExchangeDirection.Notification,
            Method = "GET",
            Path = "/Plugins/GoPay/Notification?id=300000001",
            StatusCode = 200,
            GoPayPaymentId = "300000001"
        });

        var stored = (await Exchanges.Table.ToListAsync()).OrderBy(exchange => exchange.Id).ToList();
        stored.Should().HaveCount(2);
        stored[0].StatusCode.Should().BeNull();
        stored[0].Error.Should().Be("The request timed out");
        stored[0].RequestContent.Should().BeNull("an empty text is stored as no text");
        stored[0].OrderId.Should().BeNull();
        stored[0].CreatedOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        stored[1].Direction.Should().Be(GoPayExchangeDirection.Notification);
        stored[1].GoId.Should().BeNull("a notification carries the payment identifier only");
        stored[1].Error.Should().BeNull();
        stored[1].CreatedOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1), "a missing time is the time of recording");
    }

    [Test]
    public async Task ValuesLongerThanTheirColumnsAreCut()
    {
        //the payment identifier of a notification comes from the address of the request: anybody can send any length
        var record = NewRecord(recordContent: false);
        record.Method = "PROPPATCHING";
        record.GoId = new string('8', 80);
        record.GoPayPaymentId = new string('3', 500);

        await NewRecorder().RecordAsync(record);

        var stored = await Exchanges.Table.SingleAsync();
        stored.Method.Should().Be("PROPPATCHI");
        stored.GoId.Should().Be(new string('8', 50));
        stored.GoPayPaymentId.Should().Be(new string('3', 100));
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task TextThatCannotBeRedactedIsNotStoredAndTheRowIsKept()
    {
        var recorder = NewRecorder();
        recorder.RedactionFails = true;

        await FluentActions.Awaiting(() => recorder.RecordAsync(NewRecord(recordContent: true))).Should().NotThrowAsync();

        var stored = await Exchanges.Table.SingleAsync();
        stored.Error.Should().BeNull();
        stored.RequestContent.Should().BeNull();
        stored.ResponseContent.Should().BeNull();
        stored.Path.Should().Be("/payments");
        stored.StatusCode.Should().Be(409);
        VerifyLoggedOnce("An exchange with GoPay was recorded without its texts");
    }

    [Test]
    public async Task RecordingNeverThrows()
    {
        var failingRepository = new Mock<IRepository<GoPayExchange>>();
        failingRepository.Setup(repository => repository.InsertAsync(It.IsAny<GoPayExchange>(), It.IsAny<bool>()))
            .ThrowsAsync(new InvalidOperationException("the database is away"));
        var recorder = NewRecorder(failingRepository.Object);

        await FluentActions.Awaiting(() => recorder.RecordAsync(NewRecord(recordContent: true))).Should().NotThrowAsync();
        VerifyLoggedOnce("An exchange with GoPay could not be recorded.");

        //the log is away as well
        _logger.Setup(logger => logger.ErrorAsync(It.IsAny<string>(), It.IsAny<Exception>(), It.IsAny<Customer>()))
            .ThrowsAsync(new InvalidOperationException("the log is away"));
        await FluentActions.Awaiting(() => recorder.RecordAsync(NewRecord(recordContent: true))).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => recorder.RecordAsync(null)).Should().NotThrowAsync();

        (await Exchanges.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task RecorderOfThePluginWorksWithTheRedactorOfThePlugin()
    {
        //the recorder as the shop builds it, with GoPayRedactor and nopCommerce's log
        var recorder = Get<IGoPayExchangeRecorder>();
        recorder.Should().BeOfType<GoPayExchangeRecorder>();

        await FluentActions.Awaiting(() => recorder.RecordAsync(NewRecord(recordContent: true))).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => recorder.RecordAsync(NewRecord(recordContent: false))).Should().NotThrowAsync();

        var stored = (await Exchanges.Table.ToListAsync()).OrderBy(exchange => exchange.Id).ToList();
        stored.Should().HaveCount(2);
        stored.Should().OnlyContain(exchange => exchange.Path == "/payments" && exchange.StatusCode == 409);
        (stored[0].RequestContent + stored[0].ResponseContent).Should().NotContain(SECRET, "client_secret and payment_secret are never stored");
        stored[1].RequestContent.Should().BeNull();
        stored[1].ResponseContent.Should().BeNull();
    }

    #endregion

    #region Token

    [Test]
    public async Task ObtainedTokenLeavesItsScopesAndTimesOnTheAccountState()
    {
        var credentials = new GoPayCredentials(false, "8123456789", "client", SECRET);
        var obtainedOnUtc = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, "8123456789", "payment:read");

        await NewRecorder().RecordTokenAsync(credentials, "payment:read payment:write", obtainedOnUtc, obtainedOnUtc.AddMinutes(30));
        await NewRecorder().RecordTokenAsync(new GoPayCredentials(true, "8123456789", "client", SECRET), "payment:read", obtainedOnUtc, obtainedOnUtc.AddMinutes(30));

        var accountStates = await GetService<IRepository<GoPayAccountState>>().Table.ToListAsync();
        accountStates.Should().HaveCount(2, "the production account got its row with its first token");
        var accountState = accountStates.Single(state => !state.IsProduction);
        accountState.GrantedScopes.Should().Be("payment:read payment:write");
        accountState.TokenObtainedOnUtc.Should().Be(obtainedOnUtc);
        accountState.TokenExpiresOnUtc.Should().Be(obtainedOnUtc.AddMinutes(30));
        accountState.CredentialsAccepted.Should().BeTrue("the columns of other writers are left alone");
        (await Exchanges.Table.CountAsync()).Should().Be(0);
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task RecordingATokenNeverThrows()
    {
        var failingAccountStateService = Context.Mock<GoPayAccountStateService>();
        failingAccountStateService
            .Setup(service => service.UpdateAsync(It.IsAny<bool>(), It.IsAny<string>(), It.IsAny<Action<GoPayAccountState>>()))
            .ThrowsAsync(new InvalidOperationException("the database is away"));
        var recorder = NewRecorder(accountStateService: failingAccountStateService.Object);
        var utcNow = DateTime.UtcNow;

        await FluentActions.Awaiting(() => recorder.RecordTokenAsync(new GoPayCredentials(false, "8123456789", "client", SECRET), "payment:read", utcNow, utcNow))
            .Should().NotThrowAsync();
        VerifyLoggedOnce("An access token obtained from GoPay could not be recorded");

        await FluentActions.Awaiting(() => recorder.RecordTokenAsync(null, "payment:read", utcNow, utcNow)).Should().NotThrowAsync();
        await FluentActions.Awaiting(() => recorder.RecordTokenAsync(new GoPayCredentials(false, " ", "client", SECRET), "payment:read", utcNow, utcNow))
            .Should().NotThrowAsync();
    }

    #endregion

    #region Pruning

    [Test]
    public async Task PruningDeletesRowsOlderThanTheRetention()
    {
        var tooOld = TimeSpan.FromDays(GoPayDefaults.ExchangeRetentionDays) + TimeSpan.FromHours(1);
        var stillKept = TimeSpan.FromDays(GoPayDefaults.ExchangeRetentionDays) - TimeSpan.FromHours(1);
        await Exchanges.InsertAsync(NewExchange(tooOld), false);
        await Exchanges.InsertAsync(NewExchange(tooOld + TimeSpan.FromDays(300)), false);
        var kept = NewExchange(stillKept);
        await Exchanges.InsertAsync(kept, false);
        var recent = NewExchange(TimeSpan.Zero);
        await Exchanges.InsertAsync(recent, false);

        await NewRecorder().PruneAsync();

        (await Exchanges.Table.ToListAsync()).Select(exchange => exchange.Id).Should().BeEquivalentTo(new[] { kept.Id, recent.Id });
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task PruningRemovesTheContentOlderThanItsRetentionAndKeepsTheRows()
    {
        var tooOld = TimeSpan.FromDays(GoPayDefaults.ExchangeContentRetentionDays) + TimeSpan.FromHours(1);
        var stillKept = TimeSpan.FromDays(GoPayDefaults.ExchangeContentRetentionDays) - TimeSpan.FromHours(1);

        //more rows than one batch of the pruning takes
        var old = Enumerable.Range(0, 1203).Select(_ => NewExchange(tooOld, withContent: true)).ToList();
        old[0].ResponseContent = null;
        old[1].RequestContent = null;
        old[2].Error = "{\"error\":\"CONFLICT\"}";
        await Exchanges.InsertAsync(old, false);
        var kept = NewExchange(stillKept, withContent: true);
        await Exchanges.InsertAsync(kept, false);

        await NewRecorder().PruneAsync();

        var stored = await Exchanges.Table.ToListAsync();
        stored.Should().HaveCount(1204);
        stored.Where(exchange => exchange.Id != kept.Id)
            .Should().OnlyContain(exchange => exchange.RequestContent == null && exchange.ResponseContent == null && exchange.Path == "/payments/300000001");
        stored.Should().ContainSingle(exchange => exchange.Error == "{\"error\":\"CONFLICT\"}", "the error answer is not content and stays as long as the row");
        var keptStored = stored.Single(exchange => exchange.Id == kept.Id);
        keptStored.RequestContent.Should().Be("request");
        keptStored.ResponseContent.Should().Be("response");
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task PruningKeepsTheNewestRowsUpToTheRowLimit()
    {
        const int over = 37;
        await Exchanges.InsertAsync(Enumerable.Range(0, GoPayDefaults.ExchangeRetentionRows + over).Select(_ => NewExchange(TimeSpan.Zero)).ToList(), false);
        var ids = (await Exchanges.Table.Select(exchange => exchange.Id).ToListAsync()).OrderBy(id => id).ToList();
        ids.Should().HaveCount(GoPayDefaults.ExchangeRetentionRows + over);
        var recorder = NewRecorder();

        await recorder.PruneAsync();

        var keptIds = (await Exchanges.Table.Select(exchange => exchange.Id).ToListAsync()).OrderBy(id => id).ToList();
        keptIds.Should().HaveCount(GoPayDefaults.ExchangeRetentionRows);
        keptIds.Should().Equal(ids.Skip(over), "the oldest rows go");

        //at the limit nothing more goes
        await recorder.PruneAsync();
        (await Exchanges.Table.CountAsync()).Should().Be(GoPayDefaults.ExchangeRetentionRows);

        //a new exchange pushes the oldest one out at the next pruning
        await recorder.RecordAsync(NewRecord(recordContent: false));
        await recorder.PruneAsync();
        (await Exchanges.Table.CountAsync()).Should().Be(GoPayDefaults.ExchangeRetentionRows);
        (await Exchanges.Table.Select(exchange => exchange.Id).MinAsync()).Should().Be(keptIds[1]);
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task PruningAnEmptyOrSmallTableDeletesNothing()
    {
        var recorder = NewRecorder();

        await recorder.PruneAsync();
        (await Exchanges.Table.CountAsync()).Should().Be(0);

        //the records of the test data carry a fixed date; here the age matters
        foreach (var age in new[] { TimeSpan.FromDays(1), TimeSpan.Zero })
        {
            var record = NewRecord(recordContent: true);
            record.CreatedOnUtc = DateTime.UtcNow - age;
            await recorder.RecordAsync(record);
        }

        await recorder.PruneAsync();

        var stored = await Exchanges.Table.ToListAsync();
        stored.Should().HaveCount(2);
        stored.Should().OnlyContain(exchange => exchange.RequestContent != null && exchange.ResponseContent != null && exchange.Error != null);
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task PruningNeverThrows()
    {
        var failingRepository = new Mock<IRepository<GoPayExchange>>();
        failingRepository.Setup(repository => repository.DeleteAsync(It.IsAny<Expression<Func<GoPayExchange, bool>>>()))
            .ThrowsAsync(new InvalidOperationException("the database is away"));

        await FluentActions.Awaiting(() => NewRecorder(failingRepository.Object).PruneAsync()).Should().NotThrowAsync();

        VerifyLoggedOnce("The record of the exchanges with GoPay could not be pruned.");
    }

    #endregion
}

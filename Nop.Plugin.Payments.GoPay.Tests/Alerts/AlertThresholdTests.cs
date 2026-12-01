using AwesomeAssertions;
using Nop.Core.Domain.Logging;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Logging;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Alerts;

/// <summary>
/// When the merchant is alerted (ALR-5): at once about one order or payment, about payments that cannot be created
/// only when that repeats, about an unreadable event log only when it lasts, and about the same cause not again for every customer.
/// An occurrence that does not alert is still in the system log, as an ordinary entry of the plugin
/// </summary>
[TestFixture]
public class AlertThresholdTests : GoPayTest
{
    private const string SENTENCE = "Something happened.";

    private static IRepository<GoPayAlert> AlertRecords => GetService<IRepository<GoPayAlert>>();

    [SetUp]
    public async Task SetUpAsync()
    {
        await GetService<ILogger>().ClearLogAsync();
    }

    private static async Task<IList<Log>> GetLogAsync()
    {
        return (await GetService<ILogger>().GetAllLogsAsync()).OrderBy(log => log.Id).ToList();
    }

    private static async Task<IList<string>> GetAlertsAsync()
    {
        return (await GetLogAsync()).Select(log => log.ShortMessage).Where(message => message.StartsWith("GoPay alert [")).ToList();
    }

    private async Task RaiseAsync(string alertCode, int? storeId = 1, string key = null, string goPayPaymentId = null)
    {
        await Get<GoPayAlertService>().RaiseAsync(alertCode, new GoPayAlertContext
        {
            Message = SENTENCE,
            StoreId = storeId,
            Key = key,
            GoPayPaymentId = goPayPaymentId
        });
    }

    private static async Task ChangeRecordAsync(Action<GoPayAlert> change)
    {
        var record = await AlertRecords.Table.SingleAsync();
        change(record);
        await AlertRecords.UpdateAsync(record, false);
    }

    #region Payments cannot be created

    [Test]
    public async Task PaymentsThatCannotBeCreatedAlertWithTheThirdFailureWithinTenMinutes()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await GetAlertsAsync()).Should().BeEmpty();
        var log = await GetLogAsync();
        log.Should().HaveCount(2, "a failure that does not alert is still logged");
        log.Should().OnlyContain(entry => entry.LogLevel == LogLevel.Error &&
            entry.ShortMessage.StartsWith($"Payments.GoPay: {SENTENCE} Store: ") && entry.ShortMessage.EndsWith(" Order: - GoPay payment: - GoPay: -"));

        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await GetAlertsAsync()).Should().ContainSingle().Which.Should().StartWith($"GoPay alert [payment-create-failing]: {SENTENCE} Store: ");

        //and not again for every customer after that
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await GetAlertsAsync()).Should().ContainSingle();
        (await GetLogAsync()).Should().HaveCount(5);
        var record = await AlertRecords.Table.SingleAsync();
        record.AlertCode.Should().Be(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        record.OccurredCount.Should().Be(5);
        record.RaisedCount.Should().Be(1);
        record.Message.Should().Be(SENTENCE);
    }

    [Test]
    public async Task FailuresSpreadOverALongerTimeDoNotAlert()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await ChangeRecordAsync(record => record.StreakStartedOnUtc = DateTime.UtcNow - GoPayDefaults.CreateFailureWindow - TimeSpan.FromSeconds(5));

        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await GetAlertsAsync()).Should().BeEmpty();
        (await AlertRecords.Table.SingleAsync()).StreakCount.Should().Be(1, "the third failure starts a new count");
    }

    [Test]
    public async Task FailuresAreCountedPerStore()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, 1);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, 2);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, 1);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, 2);

        (await GetAlertsAsync()).Should().BeEmpty();

        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING, 2);

        (await GetAlertsAsync()).Should().ContainSingle().Which.Should().Contain(" Store: ID 2 ");
    }

    [Test]
    public async Task SameCauseAlertsAgainAfterADay()
    {
        for (var i = 0; i < 3; i++)
            await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await ChangeRecordAsync(record => record.LastRaisedOnUtc = DateTime.UtcNow - GoPayDefaults.AlertRepeatInterval - TimeSpan.FromSeconds(5));

        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);

        (await GetAlertsAsync()).Should().HaveCount(2);
        (await AlertRecords.Table.SingleAsync()).RaisedCount.Should().Be(2);
    }

    #endregion

    #region Other causes

    [Test]
    public async Task RefusedCurrencyAlertsOncePerCurrency()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.CURRENCY_REFUSED, key: "HUF");
        await RaiseAsync(GoPayDefaults.AlertCode.CURRENCY_REFUSED, key: "HUF");
        await RaiseAsync(GoPayDefaults.AlertCode.CURRENCY_REFUSED, key: "PLN");

        (await GetAlertsAsync()).Should().HaveCount(2);
        (await AlertRecords.Table.Select(record => record.AlertKey).ToListAsync()).Should().BeEquivalentTo("currency-refused:1:HUF", "currency-refused:1:PLN");
    }

    [Test]
    public async Task UnreadableEventLogAlertsOnlyWhenItLasts()
    {
        const string accountKey = "test:8123456789";
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);

        (await GetAlertsAsync()).Should().BeEmpty();
        (await GetLogAsync()).Should().OnlyContain(entry => entry.LogLevel == LogLevel.Warning);

        //an hour of failures
        await ChangeRecordAsync(record => record.StreakStartedOnUtc = DateTime.UtcNow - GoPayDefaults.EventLogUnreadableAfter - TimeSpan.FromSeconds(5));
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);

        (await GetAlertsAsync()).Should().ContainSingle().Which.Should().StartWith("GoPay alert [event-log-unreadable]: ");
    }

    [Test]
    public async Task EventLogThatWasReadAgainStartsCountingAnew()
    {
        const string accountKey = "test:8123456789";
        var alertService = Get<GoPayAlertService>();
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);
        await ChangeRecordAsync(record => record.StreakStartedOnUtc = DateTime.UtcNow - GoPayDefaults.EventLogUnreadableAfter + TimeSpan.FromMinutes(1));

        await alertService.ResolveAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, key: accountKey);
        (await AlertRecords.Table.SingleAsync()).StreakStartedOnUtc.Should().BeNull();

        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);
        await ChangeRecordAsync(record => record.StreakStartedOnUtc = record.StreakStartedOnUtc.Value.AddMinutes(-2));
        await RaiseAsync(GoPayDefaults.AlertCode.EVENT_LOG_UNREADABLE, null, accountKey);

        (await GetAlertsAsync()).Should().BeEmpty("the failures before the successful read do not count");
    }

    [Test]
    public async Task RejectedCredentialsAlertEveryTimeTheirCallerSaysItIsNews()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, key: "test:8123456789");
        await RaiseAsync(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED, key: "test:8123456789");

        (await GetAlertsAsync()).Should().HaveCount(2);
    }

    [TestCase(GoPayDefaults.AlertCode.PAYMENT_MISMATCH)]
    [TestCase(GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED)]
    [TestCase(GoPayDefaults.AlertCode.SECOND_PAYMENT)]
    [TestCase(GoPayDefaults.AlertCode.REFUND_FAILED)]
    public async Task AlertAboutAPaymentIsRaisedAtOnceAndForEachPayment(string alertCode)
    {
        await RaiseAsync(alertCode, goPayPaymentId: "300000001");
        await RaiseAsync(alertCode, goPayPaymentId: "300000002");
        await RaiseAsync(alertCode, goPayPaymentId: "300000001");

        (await GetAlertsAsync()).Should().HaveCount(2);
        (await GetLogAsync()).Should().HaveCount(3);
    }

    [Test]
    public async Task RaisedAlertsOfTheLastDaysCanBeListed()
    {
        await RaiseAsync(GoPayDefaults.AlertCode.SECOND_PAYMENT, goPayPaymentId: "300000001");
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_CREATE_FAILING);
        await RaiseAsync(GoPayDefaults.AlertCode.PAYMENT_MISMATCH, goPayPaymentId: "300000002");
        var old = await AlertRecords.Table.SingleAsync(record => record.AlertCode == GoPayDefaults.AlertCode.PAYMENT_MISMATCH);
        old.LastRaisedOnUtc = DateTime.UtcNow.AddDays(-8);
        await AlertRecords.UpdateAsync(old, false);

        var raised = await Get<GoPayAlertRecordService>().GetRaisedSinceAsync(DateTime.UtcNow.AddDays(-7));

        raised.Select(record => record.AlertCode).Should().Equal(new[] { GoPayDefaults.AlertCode.SECOND_PAYMENT },
            "the failed creation did not alert and the mismatch is older");
    }

    #endregion
}

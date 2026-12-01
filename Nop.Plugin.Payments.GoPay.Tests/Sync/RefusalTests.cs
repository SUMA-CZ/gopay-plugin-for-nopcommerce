using AwesomeAssertions;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Services.Api.Models;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// Status checks that must not change anything: a payment the shop does not know, an answer that does not match the payment
/// the shop created, an order of another payment method, GoPay that cannot be asked. The caller always gets a result, never an exception
/// </summary>
[TestFixture]
public class RefusalTests : SyncTest
{
    private async Task AssertNothingStoredAsync(GoPayPayment payment)
    {
        var stored = await ReloadPaymentAsync(payment.GoPayPaymentId);
        stored.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        stored.LastResponse.Should().BeNull();
        stored.LastCheckedOnUtc.Should().BeNull();
        (await GetOrderNotesAsync(payment.OrderId)).Should().BeEmpty();
        (await Claims.Table.CountAsync()).Should().Be(0);
    }

    #region Unknown payment

    [TestCase("300000404")]
    [TestCase("no-such-payment")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public async Task SignalAboutAPaymentTheShopDoesNotKnowChangesNothing(string goPayPaymentId)
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync(goPayPaymentId);

        result.Outcome.Should().Be(GoPaySyncOutcome.UnknownPayment);
        result.Failure.Should().Be(GoPaySyncFailure.None);
        result.Payment.Should().BeNull();
        result.Order.Should().BeNull();
        result.State.Should().BeNull();
        result.Changed.Should().BeFalse();
        Requests.Should().BeEmpty("GoPay is not asked about a payment the shop did not create");
        LogEntries.Should().BeEmpty("anyone can send such a signal; it must not fill the log");
        Alerts.Should().BeEmpty();
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
    }

    [Test]
    public async Task PaymentIsFoundWhenItsIdentifierComesWithSpaces()
    {
        var (_, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CREATED);

        (await SyncAsync($" {PAYMENT_ID} ")).Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
    }

    #endregion

    #region Mismatch

    private static IEnumerable<TestCaseData> Mismatches()
    {
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.Amount += 1)).SetArgDisplayNames("amount");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.Amount = 100)).SetArgDisplayNames("amount in major units");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.Currency = "CZK")).SetArgDisplayNames("currency");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.Currency = null)).SetArgDisplayNames("no currency");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.OrderNumber += "1")).SetArgDisplayNames("order number");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.OrderNumber = null)).SetArgDisplayNames("no order number");
        yield return new TestCaseData((Action<PaymentDetails>)(details => details.Id = SECOND_PAYMENT_ID)).SetArgDisplayNames("payment identifier");
    }

    [TestCaseSource(nameof(Mismatches))]
    public async Task PaymentThatDoesNotMatchWhatTheShopCreatedChangesNothing(Action<PaymentDetails> change)
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var details = Details(payment, GoPayDefaults.PaymentState.PAID);
        change(details);
        GoPayAnswers(PAYMENT_ID, () => Task.FromResult(details));

        var result = await SyncAsync();
        var repeated = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Refused);
        result.Failure.Should().Be(GoPaySyncFailure.PaymentMismatch);
        result.State.Should().BeNull("a state of an answer that is not about this payment is not passed on");
        result.MarkedAsPaid.Should().BeFalse();
        repeated.Outcome.Should().Be(GoPaySyncOutcome.Refused);
        repeated.Changed.Should().BeFalse();

        await AssertUnpaidAndPayableAsync(order);
        var stored = await ReloadPaymentAsync();
        stored.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        stored.LastResponse.Should().BeNull();
        stored.LastCheckedOnUtc.Should().NotBeNull();

        var expected = $"payment {PAYMENT_ID}, order number {order.CustomOrderNumber}, amount 10000 in the smallest unit of the currency, currency USD";
        var reported = $"payment {details.Id}, order number {details.OrderNumber}, amount {details.Amount} in the smallest unit of the currency, " +
            $"currency {details.Currency}, state PAID";
        var sentence = string.Format(Texts["Plugins.Payments.GoPay.Sync.Mismatch"], expected);
        var notes = await GetOrderNotesAsync(order.Id);
        notes.Should().Equal($"GoPay payment {PAYMENT_ID}: {sentence} GoPay: {reported}");
        result.Message.Should().Be(notes[0]);

        Alerts.Should().ContainSingle("the alert is raised once, not with every signal");
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.PAYMENT_MISMATCH);
        Alerts[0].Context.Message.Should().Be(sentence);
        Alerts[0].Context.GoPayDetails.Should().Be(reported);
        Alerts[0].Context.Order.Id.Should().Be(order.Id);
        Alerts[0].Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
    }

    [Test]
    public async Task CurrencyCodeInAnotherCaseIsTheSameCurrency()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var details = Details(payment, GoPayDefaults.PaymentState.PAID);
        details.Currency = "usd";
        GoPayAnswers(PAYMENT_ID, () => Task.FromResult(details));

        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
        await AssertPaidExactlyOnceAsync(order);
    }

    #endregion

    #region Another payment method

    [Test]
    public async Task OrderOfAnotherPaymentMethodIsNeverTouched()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");
        var payment = await CreatePaymentAsync(order);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Refused);
        result.Failure.Should().Be(GoPaySyncFailure.ForeignPaymentMethod);
        result.State.Should().BeNull();
        result.Changed.Should().BeFalse();
        result.Message.Should().Contain("Payments.CheckMoneyOrder");
        Requests.Should().BeEmpty("GoPay is not even asked");

        var stored = await AssertUnpaidAndPayableAsync(order);
        stored.PaymentMethodSystemName.Should().Be("Payments.CheckMoneyOrder");
        await AssertNothingStoredAsync(payment);
        Alerts.Should().BeEmpty();
        LogEntries.Should().ContainSingle();
        LogEntries[0].Level.Should().Be("Warning");
        LogEntries[0].Message.Should().StartWith("Payments.GoPay: ").And.Contain(PAYMENT_ID);
    }

    [Test]
    public async Task PaymentWhoseOrderIsGoneChangesNothing()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        payment.OrderId = int.MaxValue;
        await Get<GoPayPaymentRecordService>().UpdateAsync(payment);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Refused);
        result.Failure.Should().Be(GoPaySyncFailure.OrderNotFound);
        result.Order.Should().BeNull();
        Requests.Should().BeEmpty();
        await AssertUnpaidAndPayableAsync(order);
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error");
    }

    #endregion

    #region GoPay cannot be asked

    [Test]
    public async Task UnreachableGoPayChangesNothingAndDoesNotThrow()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay did not answer within 10 s", innerException: new TimeoutException()));

        GoPaySyncResult result = null;
        await FluentActions.Awaiting(async () => result = await SyncAsync()).Should().NotThrowAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.NoAnswer);
        result.State.Should().BeNull();
        result.Changed.Should().BeFalse();
        result.Payment.GoPayPaymentId.Should().Be(PAYMENT_ID);
        result.Order.Id.Should().Be(order.Id);
        result.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.NotChecked.NoAnswer"], PAYMENT_ID, "GoPay did not answer within 10 s"));
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
        Alerts.Should().BeEmpty();
        LogEntries.Should().ContainSingle();
        LogEntries[0].Level.Should().Be("Warning");
        LogEntries[0].Message.Should().Be($"Payments.GoPay: {result.Message} Order: {order.Id}. GoPay payment: {PAYMENT_ID}. Signal: notification.");

        //the signal comes again once GoPay answers
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();
    }

    [Test]
    public async Task PaymentGoPayDoesNotKnowChangesNothingAndAskingAgainCannotHelp()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay answered with an error", 404, "NOT_FOUND", "Payment not found", "No such payment"));

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.ADMIN);

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.PaymentNotFound);
        result.IsPermanentFailure.Should().BeTrue();
        result.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.NotChecked.PaymentNotFound"], PAYMENT_ID, "test", GO_ID,
            "HTTP 404, NOT_FOUND, Payment not found, No such payment"), "the merchant gets GoPay's own words");
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
        Alerts.Should().BeEmpty();
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error" && entry.Message.Contains("HTTP 404, NOT_FOUND"));
    }

    [TestCase(400)]
    [TestCase(403)]
    [TestCase(409)]
    [TestCase(500)]
    [TestCase(503)]
    public async Task OtherErrorOfGoPayChangesNothingAndIsWorthAskingAgain(int statusCode)
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay answered with an error", statusCode, "AN_ERROR", "Something went wrong"));

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.GoPayError);
        result.IsPermanentFailure.Should().BeFalse();
        result.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.NotChecked.GoPayError"], PAYMENT_ID,
            $"HTTP {statusCode}, AN_ERROR, Something went wrong"), "the merchant gets GoPay's own words");
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
        Alerts.Should().BeEmpty();
    }

    [Test]
    public void OnlyAnUnknownPaymentAndMissingCredentialsArePermanentFailures()
    {
        foreach (var outcome in Enum.GetValues<GoPaySyncOutcome>())
        {
            foreach (var failure in Enum.GetValues<GoPaySyncFailure>())
            {
                new GoPaySyncResult { Outcome = outcome, Failure = failure }.IsPermanentFailure.Should().Be(
                    outcome == GoPaySyncOutcome.NotChecked && failure is GoPaySyncFailure.PaymentNotFound or GoPaySyncFailure.CredentialsMissing,
                    $"{outcome} with {failure}");
            }
        }
    }

    [Test]
    public async Task AnswerWithoutAStateChangesNothing()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var details = Details(payment, null);
        GoPayAnswers(PAYMENT_ID, () => Task.FromResult(details));

        var result = await SyncAsync();
        GoPayAnswers(PAYMENT_ID, () => Task.FromResult<PaymentDetails>(null));
        var empty = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.GoPayError);
        empty.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        empty.Failure.Should().Be(GoPaySyncFailure.GoPayError);
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
    }

    [Test]
    public async Task FailureInsideTheShopIsAResultNotAnException()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new InvalidOperationException("something broke"));

        GoPaySyncResult result = null;
        await FluentActions.Awaiting(async () => result = await SyncAsync()).Should().NotThrowAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked, "the signal should come again");
        result.Failure.Should().Be(GoPaySyncFailure.Error);
        result.Message.Should().Contain("something broke");
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error");
    }

    #endregion

    #region Credentials

    [Test]
    public async Task RejectedCredentialsAreRecordedAndAlertedOnce()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay answered with an error", 401, "UNAUTHORIZED", "Invalid client credentials"));
        var accountStateService = Get<GoPayAccountStateService>();
        (await accountStateService.AreCredentialsAcceptedAsync(false, GO_ID)).Should().BeTrue();

        var result = await SyncAsync();
        var repeated = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        const string goPayDetails = "HTTP 401, UNAUTHORIZED, Invalid client credentials";
        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.CredentialsRejected);
        result.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.NotChecked.CredentialsRejected"], PAYMENT_ID, "test", GO_ID, goPayDetails));
        repeated.Failure.Should().Be(GoPaySyncFailure.CredentialsRejected);
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);

        //the account is marked: the payment option leaves the checkout without failing for each customer
        var accountState = await accountStateService.GetAsync(false, GO_ID);
        accountState.CredentialsAccepted.Should().BeFalse();
        accountState.CredentialsError.Should().Be(goPayDetails);
        accountState.CredentialsCheckedOnUtc.Should().NotBeNull();
        accountState.GrantedScopes.Should().Be(GoPayDefaults.Scopes);
        (await accountStateService.AreCredentialsAcceptedAsync(true, PRODUCTION_GO_ID)).Should().BeTrue("the other account is not affected");

        result.IsPermanentFailure.Should().BeFalse("saving working credentials makes the check possible again");
        Alerts.Should().ContainSingle("the merchant is alerted when the credentials stop working, not with every signal");
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        Alerts[0].Context.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.Alert.CredentialsRejected"], "test", GO_ID));
        Alerts[0].Context.GoPayDetails.Should().Be(goPayDetails);
        Alerts[0].Context.StoreId.Should().Be(order.StoreId);
        Alerts[0].Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error", "the repeated failure is logged, not alerted again");
        new[] { result.Message, Alerts[0].Context.Message, LogEntries[0].Message }.Should().NotContain(text => text.Contains(CLIENT_SECRET));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PaymentIsCheckedInTheEnvironmentItWasCreatedIn(bool createdInProduction)
    {
        //the merchant switched the environment while the payment was open
        var settingsProvider = Get<GoPaySettingsProvider>();
        var settings = await settingsProvider.GetSettingsAsync(0);
        settings.UseProduction = !createdInProduction;
        await SaveSettingsAsync(settings);
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, isProduction: createdInProduction);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.MarkedAsPaid.Should().BeTrue();
        Requests.Should().ContainSingle();
        var credentials = Requests[0].Credentials;
        credentials.IsProduction.Should().Be(createdInProduction);
        credentials.GoId.Should().Be(createdInProduction ? PRODUCTION_GO_ID : GO_ID);
        credentials.ClientId.Should().Be(createdInProduction ? PRODUCTION_CLIENT_ID : CLIENT_ID);
        credentials.ClientSecret.Should().Be(createdInProduction ? PRODUCTION_CLIENT_SECRET : CLIENT_SECRET);
        await AssertPaidExactlyOnceAsync(order);
    }

    [Test]
    public async Task PaymentWhoseCredentialsAreNoLongerStoredChangesNothing()
    {
        //the merchant went to production and removed the test credentials
        await SaveSettingsAsync(new GoPaySettings
        {
            UseProduction = true,
            ProductionGoId = PRODUCTION_GO_ID,
            ProductionClientId = PRODUCTION_CLIENT_ID,
            ProductionClientSecret = PRODUCTION_CLIENT_SECRET
        });
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.CredentialsMissing);
        result.Message.Should().Be(string.Format(Texts["Plugins.Payments.GoPay.Sync.NotChecked.CredentialsMissing"], PAYMENT_ID, "test", GO_ID));
        Requests.Should().BeEmpty("a test payment is never checked through the production connection");
        await AssertUnpaidAndPayableAsync(order);
        await AssertNothingStoredAsync(payment);
        Alerts.Should().BeEmpty();
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error");
    }

    [Test]
    public async Task PaymentOfAGoIdThatWasReplacedChangesNothing()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, goId: "8111111111");
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        result.Failure.Should().Be(GoPaySyncFailure.CredentialsMissing);
        Requests.Should().BeEmpty("the payment belongs to another GoPay account than the one configured now");
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    #endregion
}

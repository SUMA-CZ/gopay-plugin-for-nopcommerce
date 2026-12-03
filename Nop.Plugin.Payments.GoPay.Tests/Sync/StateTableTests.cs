using AwesomeAssertions;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Localization;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// What each state of a GoPay payment does to its order (specification 5.3), refunds left out:
/// only "paid" changes the order; every other state is recorded with the payment and noted on the order
/// </summary>
[TestFixture]
public class StateTableTests : SyncTest
{
    [Test]
    public async Task CreatedLeavesTheOrderUnpaidWithoutANote()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var details = GoPayAnswers(payment, GoPayDefaults.PaymentState.CREATED);

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.Failure.Should().Be(GoPaySyncFailure.None);
        result.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        result.ChargeFailed.Should().BeFalse();
        result.Changed.Should().BeFalse();
        result.MarkedAsPaid.Should().BeFalse();
        result.Message.Should().BeNull();
        result.Order.Id.Should().Be(order.Id);
        result.Payment.GoPayPaymentId.Should().Be(PAYMENT_ID);

        await AssertUnpaidAndPayableAsync(order);
        (await GetOrderNotesAsync(order.Id)).Should().BeEmpty("the note about the created payment is written when it is created");
        (await Claims.Table.CountAsync()).Should().Be(0);

        var stored = await ReloadPaymentAsync();
        stored.State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        stored.LastResponse.Should().Be(details.Json);
        stored.LastCheckedOnUtc.Should().NotBeNull();
        stored.LastCheckedOnUtc.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        Requests.Should().ContainSingle();
        Requests[0].PaymentId.Should().Be(PAYMENT_ID);
        Requests[0].OrderId.Should().Be(order.Id);
        Alerts.Should().BeEmpty();
        LogEntries.Should().BeEmpty();
    }

    [Test]
    public async Task PaymentMethodChosenIsNotedAsWaitingAndLeavesTheOrderUnpaid()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, "BANK_ACCOUNT");

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        result.Changed.Should().BeTrue();
        result.MarkedAsPaid.Should().BeFalse();
        await AssertUnpaidAndPayableAsync(order);
        (await GetOrderNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Waiting", "state PAYMENT_METHOD_CHOSEN, payment method BANK_ACCOUNT"));

        var stored = await ReloadPaymentAsync();
        stored.State.Should().Be(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        stored.PaymentInstrument.Should().Be("BANK_ACCOUNT");
        stored.FailReason.Should().BeNull();
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task PaidMarksTheOrderAsPaidThroughNopCommerce()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        result.Changed.Should().BeTrue();
        result.MarkedAsPaid.Should().BeTrue();
        result.Order.PaymentStatus.Should().Be(PaymentStatus.Paid, "the result carries the order as it is after the check");
        result.Order.CaptureTransactionId.Should().Be(PAYMENT_ID);

        await AssertPaidExactlyOnceAsync(order);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.PAID);

        //nopCommerce moved the order on by its own rules: nothing is to be shipped, so a paid order is complete
        EventRecorder.StatusChanges.Where(change => change.OrderId == order.Id).Select(change => change.Current)
            .Should().Contain(OrderStatus.Complete);
        LogEntries.Should().BeEmpty();
    }

    [Test]
    public async Task PaidNoteNamesThePaymentMethodGoPayReports()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID, "PAYMENT_CARD");

        await SyncAsync();

        (await GetPaymentNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID, payment method PAYMENT_CARD"));
        (await ReloadPaymentAsync()).PaymentInstrument.Should().Be("PAYMENT_CARD");
    }

    [Test]
    public async Task CanceledWithoutAFailedAttemptLeavesTheOrderUnpaidAndPayable()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        result.ChargeFailed.Should().BeFalse();
        result.Changed.Should().BeTrue();
        await AssertUnpaidAndPayableAsync(order);
        (await GetOrderNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Cancelled", "state CANCELED"));
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task CanceledAfterAFailedAttemptIsNotedWithGoPaysReason()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED, "PAYMENT_CARD", "Issuer declined the authorisation", chargeFailed: true);

        var result = await SyncAsync();

        result.State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        result.ChargeFailed.Should().BeTrue();
        await AssertUnpaidAndPayableAsync(order);
        (await GetOrderNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Failed",
            "state CANCELED, payment method PAYMENT_CARD, reason of the failure: Issuer declined the authorisation"));

        var stored = await ReloadPaymentAsync();
        stored.FailReason.Should().Be("Issuer declined the authorisation");
        stored.PaymentInstrument.Should().Be("PAYMENT_CARD");
    }

    [Test]
    public async Task TimeoutedLeavesTheOrderUnpaidAndPayable()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.TIMEOUTED);

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.TIMEOUTED);
        result.ChargeFailed.Should().BeFalse();
        await AssertUnpaidAndPayableAsync(order);
        (await GetOrderNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Expired", "state TIMEOUTED"));
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.TIMEOUTED);
    }

    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, false, "Waiting")]
    [TestCase(GoPayDefaults.PaymentState.CANCELED, false, "Cancelled")]
    [TestCase(GoPayDefaults.PaymentState.CANCELED, true, "Failed")]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED, false, "Expired")]
    public async Task NoteOfAnotherPaymentDoesNotSayThatAPaidOrderCanBePaid(string state, bool chargeFailed, string resourceName)
    {
        var order = await CreateOrderAsync();
        var other = await CreatePaymentAsync(order);
        var payment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync(SECOND_PAYMENT_ID);

        GoPayAnswers(other, state, chargeFailed: chargeFailed);
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, $"Plugins.Payments.GoPay.Sync.State.{resourceName}.OrderClosed", $"state {state}"));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
    }

    [Test]
    public async Task NoteOfAnExpiredPaymentDoesNotSayThatACancelledOrderCanBePaid()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.CancelOrderAsync(await ReloadOrderAsync(order.Id), false);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.TIMEOUTED);

        await SyncAsync();

        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Expired.OrderClosed", "state TIMEOUTED"));
    }

    [Test]
    public async Task TextTheMerchantBrokeDoesNotKeepAnOrderUnpaid()
    {
        const string resourceName = "Plugins.Payments.GoPay.Sync.Values.State";
        var localizationService = GetService<ILocalizationService>();
        var languageId = (await GetService<ILanguageService>().GetAllLanguagesAsync()).First().Id;
        await localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string> { [resourceName] = "state {state}" }, languageId);
        try
        {
            var (order, payment) = await CreateOrderWithPaymentAsync();
            GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

            await SyncAsync();

            await AssertPaidExactlyOnceAsync(order);
        }
        finally
        {
            await localizationService.AddOrUpdateLocaleResourceAsync(new Dictionary<string, string> { [resourceName] = Texts[resourceName] }, languageId);
        }
    }

    [Test]
    public async Task LanguageWithoutTheTextsGetsEnglishNotesForEveryState()
    {
        await Get<GoPayLocaleService>().UninstallAsync();
        try
        {
            var (order, payment) = await CreateOrderWithPaymentAsync();
            GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
            await SyncAsync();
            GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
            await SyncAsync();

            (await GetPaymentNotesAsync(order.Id)).Should().Equal(
                Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Waiting", "state PAYMENT_METHOD_CHOSEN"),
                Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"));
        }
        finally
        {
            await Get<GoPayLocaleService>().InstallAsync();
        }
    }

    [Test]
    public async Task AuthorizedIsRecordedNotedAndLoggedWithoutAnError()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.AUTHORIZED, "PAYMENT_CARD");

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.Failure.Should().Be(GoPaySyncFailure.None);
        result.State.Should().Be(GoPayDefaults.PaymentState.AUTHORIZED);
        await AssertUnpaidAndPayableAsync(order);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.AUTHORIZED);

        var note = Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Authorized", "state AUTHORIZED, payment method PAYMENT_CARD");
        (await GetOrderNotesAsync(order.Id)).Should().Equal(note);
        LogEntries.Should().ContainSingle();
        LogEntries[0].Level.Should().Be("Warning");
        LogEntries[0].Message.Should().StartWith($"[GoPay] {note}").And.Contain($"Order: {order.Id}.").And.Contain("Signal: notification.");
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task UnknownStateIsRecordedNotedAndLoggedWithoutAnError()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, "SOMETHING_NEW");

        var first = await SyncAsync();
        var second = await SyncAsync();

        first.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        first.Failure.Should().Be(GoPaySyncFailure.None);
        first.State.Should().Be("SOMETHING_NEW", "the state passes through as GoPay sent it");
        first.Changed.Should().BeTrue();
        second.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        second.Changed.Should().BeFalse();

        await AssertUnpaidAndPayableAsync(order);
        (await ReloadPaymentAsync()).State.Should().Be("SOMETHING_NEW");
        (await GetOrderNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Unknown", "state SOMETHING_NEW"));
        LogEntries.Should().ContainSingle("the unknown state is logged once, not with every signal");
        LogEntries[0].Level.Should().Be("Warning");
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task UnknownStateLongerThanItsColumnDoesNotFailTheCheck()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var state = new string('X', 80);
        GoPayAnswers(payment, state);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        (await ReloadPaymentAsync()).State.Should().Be(new string('X', 50));
        await AssertUnpaidAndPayableAsync(order);
    }

    [Test]
    public async Task StatesOfOnePaymentAreNotedInTheOrderTheyArrive()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();

        GoPayAnswers(payment, GoPayDefaults.PaymentState.CREATED);
        await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, "BANK_ACCOUNT");
        await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID, "BANK_ACCOUNT");
        await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);
        await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        (await GetPaymentNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Waiting", "state PAYMENT_METHOD_CHOSEN, payment method BANK_ACCOUNT"),
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID, payment method BANK_ACCOUNT"));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
    }

    [Test]
    public async Task NotesAreHiddenFromTheCustomer()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        await SyncAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED, failReason: "Issuer declined the authorisation", chargeFailed: true);
        await SyncAsync();

        var notes = await GetService<IRepository<OrderNote>>().Table.Where(note => note.OrderId == order.Id).ToListAsync();
        notes.Should().HaveCount(2);
        notes.Should().OnlyContain(note => !note.DisplayToCustomer);
    }

    [Test]
    public async Task RepeatedSignalsChangeNothingThatIsUpToDate()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED);

        var first = await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);
        var second = await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);
        var third = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        first.Changed.Should().BeTrue();
        second.Changed.Should().BeFalse();
        third.Changed.Should().BeFalse();
        new[] { first, second, third }.Should().OnlyContain(result => result.Outcome == GoPaySyncOutcome.Synchronized &&
            result.State == GoPayDefaults.PaymentState.CANCELED);
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle();
        (await Claims.Table.CountAsync()).Should().Be(1);
        await AssertUnpaidAndPayableAsync(order);
        Requests.Should().HaveCount(3, "every signal asks GoPay; the signal itself is never trusted");
    }

    [Test]
    public async Task LateAnswerDoesNotPutAClosedPaymentBack()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED, failReason: "Issuer declined the authorisation", chargeFailed: true);
        await SyncAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.CANCELED, "the result reports what is stored, which is newer than the answer");
        result.ChargeFailed.Should().BeTrue();
        result.Changed.Should().BeFalse();
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle();
    }

    [Test]
    public async Task AnswerOvertakenByANewerOneWhileItWasOnItsWayDoesNotPutThePaymentBack()
    {
        //this request asked GoPay while the payment was still waiting; before its answer arrives,
        //the payment is paid and another request brings the order in step
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var waiting = Details(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        var asked = false;
        GoPayAnswers(PAYMENT_ID, async () =>
        {
            if (asked)
                return Details(payment, GoPayDefaults.PaymentState.PAID);

            asked = true;
            (await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION)).MarkedAsPaid.Should().BeTrue();

            return waiting;
        });

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        result.MarkedAsPaid.Should().BeFalse();
        result.Order.PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.PAID);
        await AssertPaidExactlyOnceAsync(order);
    }
}

using System.Collections.Concurrent;
using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Plugin.Payments.GoPay.Tests.Storage;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Sync;

/// <summary>
/// "Paid exactly once": however many signals about a paid payment arrive, one after another, together, or after a request
/// that died, the order is marked as paid once: one note of nopCommerce, one note of the plugin, one OrderPaidEvent,
/// one set of "order paid" e-mails.
/// The test database (SQLite) has a single connection, so status checks started together do not really run in parallel there.
/// The orders in which two requests can interleave are therefore played one by one: "the other request" runs at an exact place
/// of the first one (see <see cref="InterleavedClaimService"/> and Storage/InterleavedRepository).
/// That the unique index holds under real parallel inserts is checked on PostgreSQL in the test environment
/// </summary>
[TestFixture]
public class PaidOnceTests : SyncTest
{
    /// <summary>
    /// The places of a status check of a paid payment at which another request can get in
    /// </summary>
    public enum Moment
    {
        /// <summary>The state is stored, the claim of the order is not tried yet</summary>
        BeforeTheOrderIsClaimed,

        /// <summary>Both requests found no claim; the other one inserts first and this one's insert is refused</summary>
        WhileTheOrderIsClaimed,

        /// <summary>This request has the claim and has not read the order yet</summary>
        AfterTheOrderIsClaimed,

        /// <summary>This request has read and checked the order and is about to mark it</summary>
        BeforeTheOrderIsMarked,

        /// <summary>The order is marked; the note of the plugin is not claimed yet</summary>
        AfterTheOrderIsMarked,

        /// <summary>This request has the claim of the note and has not written it yet</summary>
        BeforeTheNoteIsWritten,

        /// <summary>The note is written, its claim is not completed yet</summary>
        AfterTheNoteIsWritten,

        /// <summary>Everything is done except completing the claim of the order</summary>
        BeforeTheClaimOfTheOrderIsCompleted
    }

    private static readonly string _paidNoteKey = GoPayDefaults.GetNoteClaimKey(PAYMENT_ID, GoPayDefaults.PaymentState.PAID);

    private InterleavedClaimService _claimService;

    /// <summary>
    /// Use a claim service with hooks in "this request"
    /// </summary>
    private InterleavedClaimService UseInterleavedClaimService()
    {
        _claimService = Context.Create<InterleavedClaimService>();
        Context.Use<GoPayClaimService>(_claimService);

        return _claimService;
    }

    /// <summary>
    /// Let something happen in "this request" right before nopCommerce marks the order as paid:
    /// the order is read and checked by then
    /// </summary>
    private void BeforeTheOrderIsMarked(Func<Task> action)
    {
        var orderProcessingService = OrderProcessingService;
        var interleaved = new Mock<IOrderProcessingService>(MockBehavior.Strict);
        interleaved.Setup(service => service.CanMarkOrderAsPaid(It.IsAny<Order>())).Returns((Order order) => orderProcessingService.CanMarkOrderAsPaid(order));
        interleaved.Setup(service => service.MarkOrderAsPaidAsync(It.IsAny<Order>())).Returns(async (Order order) =>
        {
            await action();
            await orderProcessingService.MarkOrderAsPaidAsync(order);
        });
        Context.Use(interleaved.Object);
    }

    /// <summary>
    /// Arrange that the action runs once, at the passed place of "this request"
    /// </summary>
    private void At(Moment moment, int orderId, Func<Task> action)
    {
        var paidKey = GoPayDefaults.GetPaidClaimKey(orderId);
        var done = false;
        async Task once(bool here)
        {
            if (!here || done)
                return;

            done = true;
            await action();
        }

        switch (moment)
        {
            case Moment.BeforeTheOrderIsClaimed:
                UseInterleavedClaimService().BeforeTryClaim = key => once(key == paidKey);
                break;
            case Moment.WhileTheOrderIsClaimed:
                var repository = new InterleavedRepository<GoPayClaim>(Claims);
                repository.BeforeNextInsert(action);
                Context.Use(new GoPayClaimService(repository.Object));
                break;
            case Moment.AfterTheOrderIsClaimed:
                UseInterleavedClaimService().AfterTryClaim = (key, won) => once(key == paidKey && won);
                break;
            case Moment.BeforeTheOrderIsMarked:
                BeforeTheOrderIsMarked(() => once(true));
                break;
            case Moment.AfterTheOrderIsMarked:
                UseInterleavedClaimService().BeforeTryClaim = key => once(key == _paidNoteKey);
                break;
            case Moment.BeforeTheNoteIsWritten:
                UseInterleavedClaimService().AfterTryClaim = (key, won) => once(key == _paidNoteKey && won);
                break;
            case Moment.AfterTheNoteIsWritten:
                UseInterleavedClaimService().BeforeComplete = key => once(key == _paidNoteKey);
                break;
            case Moment.BeforeTheClaimOfTheOrderIsCompleted:
                UseInterleavedClaimService().BeforeComplete = key => once(key == paidKey);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(moment));
        }
    }

    /// <summary>
    /// Make an uncompleted claim as old as a claim whose owner died long enough ago to be taken over
    /// </summary>
    private static async Task MakeClaimStaleAsync(string claimKey)
    {
        var claim = await Claims.Table.SingleAsync(stored => stored.ClaimKey == claimKey);
        claim.CompletedOnUtc.Should().BeNull();
        claim.CreatedOnUtc = DateTime.UtcNow - GoPayDefaults.StaleClaimAge - TimeSpan.FromMinutes(1);
        await Claims.UpdateAsync(claim, false);
    }

    #region One after another

    [Test]
    public async Task PaidTwiceInARowMarksTheOrderOnce()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var first = await SyncAsync(source: GoPayDefaults.SignalSource.RETURN);
        var second = await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);

        first.MarkedAsPaid.Should().BeTrue();
        first.Changed.Should().BeTrue();
        second.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        second.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        second.MarkedAsPaid.Should().BeFalse();
        second.Changed.Should().BeFalse();
        second.Order.PaymentStatus.Should().Be(PaymentStatus.Paid);

        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task PaidReportedByEverySignalOfSeveralRequestsMarksTheOrderOnce()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID, "PAYMENT_CARD");

        var sources = new[]
        {
            GoPayDefaults.SignalSource.RETURN, GoPayDefaults.SignalSource.NOTIFICATION, GoPayDefaults.SignalSource.EVENT_LOG,
            GoPayDefaults.SignalSource.WEBHOOK, GoPayDefaults.SignalSource.ORDER_OPENED, GoPayDefaults.SignalSource.ADMIN
        };
        var results = new List<GoPaySyncResult>();
        foreach (var source in sources)
            results.Add(await NewRequest().SynchronizeAsync(PAYMENT_ID, source));

        results.Should().OnlyContain(result => result.Outcome == GoPaySyncOutcome.Synchronized && result.State == GoPayDefaults.PaymentState.PAID);
        results.Count(result => result.MarkedAsPaid).Should().Be(1);
        results.Count(result => result.Changed).Should().Be(1);

        var paidOrder = await ReloadOrderAsync(order.Id);
        paidOrder.PaymentStatus.Should().Be(PaymentStatus.Paid);
        paidOrder.CaptureTransactionId.Should().Be(PAYMENT_ID);
        (await GetOrderNotesAsync(order.Id)).Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1);
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await CountOrderPaidEmailsAsync(order)).Should().Be(2);
    }

    #endregion

    #region Two requests interleaved

    [TestCase(Moment.BeforeTheOrderIsClaimed)]
    [TestCase(Moment.WhileTheOrderIsClaimed)]
    [TestCase(Moment.AfterTheOrderIsClaimed)]
    [TestCase(Moment.BeforeTheOrderIsMarked)]
    [TestCase(Moment.AfterTheOrderIsMarked)]
    [TestCase(Moment.BeforeTheNoteIsWritten)]
    [TestCase(Moment.AfterTheNoteIsWritten)]
    [TestCase(Moment.BeforeTheClaimOfTheOrderIsCompleted)]
    public async Task TwoRequestsForOnePaidPaymentInterleavedMarkTheOrderOnce(Moment moment)
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        GoPaySyncResult other = null;
        At(moment, order.Id, async () => other = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.RETURN));

        var result = await SyncAsync(source: GoPayDefaults.SignalSource.NOTIFICATION);

        other.Should().NotBeNull("the other request ran at the chosen place");
        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        result.Order.PaymentStatus.Should().Be(PaymentStatus.Paid);
        other.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        new[] { result, other }.Count(request => request.MarkedAsPaid).Should().Be(1);

        if (moment is Moment.AfterTheOrderIsClaimed or Moment.BeforeTheOrderIsMarked)
        {
            //the other request could not see whether the owner of the claim would finish: it asks for the signal to come again
            other.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
            other.Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
            other.Changed.Should().BeFalse();
            other.Order.PaymentStatus.Should().Be(PaymentStatus.Pending);
            LogEntries.Should().ContainSingle(entry => entry.Level == "Warning");
        }
        else
        {
            other.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
            other.Order.PaymentStatus.Should().Be(PaymentStatus.Paid);
            LogEntries.Should().BeEmpty();
        }

        //the signal that comes again, and any later one, finds everything done
        var later = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        later.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        later.Changed.Should().BeFalse();

        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [TestCase(Moment.BeforeTheOrderIsClaimed)]
    [TestCase(Moment.AfterTheOrderIsClaimed)]
    [TestCase(Moment.BeforeTheOrderIsMarked)]
    [TestCase(Moment.AfterTheOrderIsMarked)]
    [TestCase(Moment.BeforeTheNoteIsWritten)]
    [TestCase(Moment.BeforeTheClaimOfTheOrderIsCompleted)]
    public async Task ManyRequestsForOnePaidPaymentAtTheSamePlaceMarkTheOrderOnce(Moment moment)
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var others = new List<GoPaySyncResult>();
        At(moment, order.Id, async () =>
        {
            for (var i = 0; i < 5; i++)
                others.Add(await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));
        });

        var result = await SyncAsync();

        others.Should().HaveCount(5);
        others.Append(result).Count(request => request.MarkedAsPaid).Should().Be(1);
        (await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG)).Changed.Should().BeFalse();
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    #endregion

    #region Started together

    [Test]
    public async Task ManyRequestsStartedTogetherMarkTheOrderOnce()
    {
        //not a proof of safety under parallel calls: the single connection of the test database serializes them
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION)));

        results.Should().OnlyContain(result => result.Outcome == GoPaySyncOutcome.Synchronized);
        results.Count(result => result.MarkedAsPaid).Should().Be(1);
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public void ManyRequestsThatTakeTurnsAtEveryStepMarkTheOrderOnce()
    {
        //every request gives way to the others before GoPay answers, before and after each claim and before the order is marked,
        //and while it waits for the owner of the claim. All of them run on one thread (the database connection is not safe for more),
        //so they proceed in turns: all ask GoPay, all try the claim, one gets it and marks while the others watch
        const int requests = 12;
        var results = new ConcurrentBag<GoPaySyncResult>();
        Order order = null;

        SingleThread.Run(async () =>
        {
            await ActivateOrderPaidEmailsAsync();
            (order, var payment) = await CreateOrderWithPaymentAsync();
            var details = Details(payment, GoPayDefaults.PaymentState.PAID);
            GoPayAnswers(PAYMENT_ID, async () =>
            {
                await Task.Yield();
                return details;
            });
            FastSynchronizer.WaitTime = TimeSpan.FromSeconds(30);

            GoPaySynchronizer newTurnTakingRequest()
            {
                var context = NewContext();

                var claimService = context.Create<InterleavedClaimService>();
                claimService.BeforeTryClaim = async _ => await Task.Yield();
                claimService.AfterTryClaim = async (_, _) => await Task.Yield();
                claimService.BeforeComplete = async _ => await Task.Yield();
                context.Use<GoPayClaimService>(claimService);

                var orderProcessingService = OrderProcessingService;
                var turnTaking = new Mock<IOrderProcessingService>(MockBehavior.Strict);
                turnTaking.Setup(service => service.CanMarkOrderAsPaid(It.IsAny<Order>())).Returns((Order checkedOrder) => orderProcessingService.CanMarkOrderAsPaid(checkedOrder));
                turnTaking.Setup(service => service.MarkOrderAsPaidAsync(It.IsAny<Order>())).Returns(async (Order markedOrder) =>
                {
                    await Task.Yield();
                    await orderProcessingService.MarkOrderAsPaidAsync(markedOrder);
                    await Task.Yield();
                });
                context.Use(turnTaking.Object);

                return context.Create<FastSynchronizer>();
            }

            await Task.WhenAll(Enumerable.Range(0, requests).Select(async _ =>
                results.Add(await newTurnTakingRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION))));

            await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
        });

        results.Should().HaveCount(requests);
        results.Should().OnlyContain(result => result.Outcome == GoPaySyncOutcome.Synchronized && result.State == GoPayDefaults.PaymentState.PAID);
        results.Count(result => result.MarkedAsPaid).Should().Be(1);
        results.Count(result => result.Changed).Should().BeInRange(1, 2, "one request marks the order; the note is written by it or by one that saw the order marked");
        Requests.Should().HaveCount(requests);
    }

    #endregion

    #region A request that died

    [Test]
    public async Task ClaimLeftByARequestThatDiedBeforeMarkingIsTakenOverAfterTheStaleAge()
    {
        //the process stopped right after the claim was inserted: nothing else was done
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await Claims.InsertAsync(new GoPayClaim
        {
            ClaimKey = GoPayDefaults.GetPaidClaimKey(order.Id),
            OrderId = order.Id,
            CreatedOnUtc = DateTime.UtcNow - GoPayDefaults.StaleClaimAge + TimeSpan.FromMinutes(1)
        }, false);

        //a signal before the stale age: the owner of the claim may still be working
        var early = await SyncAsync(source: GoPayDefaults.SignalSource.EVENT_LOG);

        early.Outcome.Should().Be(GoPaySyncOutcome.NotChecked, "the signal has to come again");
        early.Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
        early.State.Should().Be(GoPayDefaults.PaymentState.PAID);
        early.MarkedAsPaid.Should().BeFalse();
        early.Message.Should().Contain(PAYMENT_ID);
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await GetOrderNotesAsync(order.Id)).Should().BeEmpty();
        EventRecorder.PaidOrderIds.Should().BeEmpty();

        //a signal after the stale age takes the claim over
        await MakeClaimStaleAsync(GoPayDefaults.GetPaidClaimKey(order.Id));
        var late = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        var repeated = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        late.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        late.MarkedAsPaid.Should().BeTrue();
        repeated.Changed.Should().BeFalse();
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task RequestThatFailsWhileMarkingLeavesItsClaimToALaterSignal()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        BeforeTheOrderIsMarked(() => throw new InvalidOperationException("the database is away"));

        var failed = await SyncAsync();

        failed.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        failed.Failure.Should().Be(GoPaySyncFailure.Error);
        failed.MarkedAsPaid.Should().BeFalse();
        failed.Message.Should().Contain("the database is away");
        LogEntries.Should().ContainSingle(entry => entry.Level == "Error" && entry.Message.Contains("the database is away"));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await Claims.Table.SingleAsync()).CompletedOnUtc.Should().BeNull("the claim is not completed, so that it can be taken over");

        (await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION)).Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);

        await MakeClaimStaleAsync(GoPayDefaults.GetPaidClaimKey(order.Id));
        (await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG)).MarkedAsPaid.Should().BeTrue();
        (await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG)).Changed.Should().BeFalse();
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task TwoSignalsAfterTheStaleAgeTakeTheClaimOverOnce()
    {
        //both requests found the stale claim; the other one takes it over and marks before the delete of this one runs
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await Claims.InsertAsync(new GoPayClaim
        {
            ClaimKey = GoPayDefaults.GetPaidClaimKey(order.Id),
            OrderId = order.Id,
            CreatedOnUtc = DateTime.UtcNow - GoPayDefaults.StaleClaimAge - TimeSpan.FromMinutes(1)
        }, false);
        var repository = new InterleavedRepository<GoPayClaim>(Claims);
        GoPaySyncResult other = null;
        repository.BeforeNextDelete(async () => other = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));
        Context.Use(new GoPayClaimService(repository.Object));

        var result = await SyncAsync();

        other.MarkedAsPaid.Should().BeTrue();
        result.MarkedAsPaid.Should().BeFalse();
        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task OrderMarkedByARequestThatDiedBeforeItsNoteIsFinishedByTheNextSignal()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        UseInterleavedClaimService().BeforeTryClaim = key => key == _paidNoteKey ? throw new InvalidOperationException("the process stopped") : Task.CompletedTask;

        var died = await SyncAsync();

        died.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        died.Failure.Should().Be(GoPaySyncFailure.Error);
        died.MarkedAsPaid.Should().BeTrue("the result says what was done before the failure");
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await GetPaymentNotesAsync(order.Id)).Should().BeEmpty();
        (await Claims.Table.SingleAsync()).CompletedOnUtc.Should().BeNull();

        //the next signal does not wait for the stale age: the order shows that it was paid by this payment
        var next = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        next.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        next.MarkedAsPaid.Should().BeFalse();
        next.Changed.Should().BeTrue("it wrote the note");
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task OrderLeftPaidAndPendingByARequestThatDiedIsFinishedOnce()
    {
        //the process stopped right after nopCommerce had saved "paid": the order was not moved on, no event, no e-mails
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        BeforeTheOrderIsMarked(async () =>
        {
            var marked = await ReloadOrderAsync(order.Id);
            marked.PaymentStatus = PaymentStatus.Paid;
            marked.PaidDateUtc = DateTime.UtcNow;
            marked.CaptureTransactionId = PAYMENT_ID;
            await GetService<IOrderService>().UpdateOrderAsync(marked);

            throw new InvalidOperationException("the process stopped");
        });
        (await SyncAsync()).Failure.Should().Be(GoPaySyncFailure.Error);
        EventRecorder.PaidOrderIds.Should().BeEmpty();

        //the owner of the claim may still be at it: the signal has to come again
        var early = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        early.Outcome.Should().Be(GoPaySyncOutcome.NotChecked);
        early.Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
        (await GetPaymentNotesAsync(order.Id)).Should().BeEmpty();

        await MakeClaimStaleAsync(GoPayDefaults.GetPaidClaimKey(order.Id));
        var late = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        var repeated = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        late.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        repeated.Changed.Should().BeFalse();
        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    [Test]
    public async Task NoteWrittenByARequestThatDiedBeforeCompletingItsClaimIsNotWrittenAgain()
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        UseInterleavedClaimService().BeforeComplete = key => key == _paidNoteKey ? throw new InvalidOperationException("the process stopped") : Task.CompletedTask;

        (await SyncAsync()).Failure.Should().Be(GoPaySyncFailure.Error);
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();
        (await Claims.Table.ToListAsync()).Should().OnlyContain(claim => claim.CompletedOnUtc == null);

        //before the stale age nobody touches the note; the order is seen to be paid by this payment
        var next = await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION);
        next.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        next.Changed.Should().BeFalse();
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();

        //after the stale age the claim of the note is taken over and the note that exists is kept as the one note
        await MakeClaimStaleAsync(_paidNoteKey);
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        await AssertPaidExactlyOnceAsync(order, orderPaidEmails: 2);
    }

    #endregion

    #region Two payments of one order

    [TestCase(Moment.AfterTheOrderIsClaimed)]
    [TestCase(Moment.BeforeTheOrderIsMarked)]
    [TestCase(Moment.AfterTheOrderIsMarked)]
    [TestCase(Moment.BeforeTheNoteIsWritten)]
    [TestCase(Moment.BeforeTheClaimOfTheOrderIsCompleted)]
    public async Task TwoPaidPaymentsOfOneOrderInterleavedMarkTheOrderOnceAndReportTheOther(Moment moment)
    {
        await ActivateOrderPaidEmailsAsync();
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var secondPayment = await CreatePaymentAsync(order, SECOND_PAYMENT_ID);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        GoPayAnswers(secondPayment, GoPayDefaults.PaymentState.PAID);

        GoPaySyncResult other = null;
        At(moment, order.Id, async () => other = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));

        var result = await SyncAsync();

        result.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        result.MarkedAsPaid.Should().BeTrue();
        other.MarkedAsPaid.Should().BeFalse();

        //the signal of the second payment comes again where it could not be decided
        if (other.Outcome == GoPaySyncOutcome.NotChecked)
        {
            other.Failure.Should().Be(GoPaySyncFailure.EffectInProgress);
            other = await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        }
        other.Outcome.Should().Be(GoPaySyncOutcome.Synchronized);
        await NewRequest().SynchronizeAsync(PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);
        await NewRequest().SynchronizeAsync(SECOND_PAYMENT_ID, GoPayDefaults.SignalSource.EVENT_LOG);

        var paidOrder = await ReloadOrderAsync(order.Id);
        paidOrder.PaymentStatus.Should().Be(PaymentStatus.Paid);
        paidOrder.CaptureTransactionId.Should().Be(PAYMENT_ID);
        (await GetOrderNotesAsync(order.Id)).Count(note => note == MARKED_AS_PAID_NOTE).Should().Be(1);
        EventRecorder.PaidOrderIds.Should().Equal(order.Id);
        (await CountOrderPaidEmailsAsync(order)).Should().Be(2);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"));
        (await GetPaymentNotesAsync(order.Id, SECOND_PAYMENT_ID)).Should().Equal(
            Note(SECOND_PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.SecondPayment", "state PAID", PAYMENT_ID));
        Alerts.Should().ContainSingle();
        Alerts[0].Code.Should().Be(GoPayDefaults.AlertCode.SECOND_PAYMENT);
        Alerts[0].Context.GoPayPaymentId.Should().Be(SECOND_PAYMENT_ID);
    }

    #endregion
}

using AwesomeAssertions;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Events;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Sync;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Orders;

/// <summary>
/// When an order is cancelled, its GoPay payment that nobody has tried to pay is cancelled at GoPay (PAY-7).
/// A payment that is under way cannot be stopped; whatever GoPay says, the order is cancelled and nothing throws
/// </summary>
[TestFixture]
public class CancellationTests : SyncTest
{
    private List<(GoPayCredentials Credentials, string PaymentId, int? OrderId)> _cancellations;
    private Func<Exception> _cancellationFailure;

    [SetUp]
    public void SetUpCancellation()
    {
        _cancellations = new List<(GoPayCredentials, string, int?)>();
        _cancellationFailure = null;
        Client.Setup(client => client.CancelPaymentAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<int?>()))
            .Returns((GoPayCredentials credentials, string paymentId, int? orderId) =>
            {
                _cancellations.Add((credentials, paymentId, orderId));

                return _cancellationFailure is null ? Task.CompletedTask : throw _cancellationFailure();
            });
    }

    /// <summary>
    /// Cancel the order the way nopCommerce does and let the plugin hear of it
    /// </summary>
    private async Task CancelOrderAsync(Order order)
    {
        var stored = await ReloadOrderAsync(order.Id);
        var previousStatus = stored.OrderStatus;
        await OrderProcessingService.CancelOrderAsync(stored, false);

        await Context.Create<EventConsumer>().HandleEventAsync(new OrderStatusChangedEvent(await ReloadOrderAsync(order.Id), previousStatus));
    }

    private static GoPayApiException Conflict()
    {
        return new GoPayApiException("GoPay answered HTTP 409", 409, "CONFLICT", "Payment can only be canceled in the CREATED state");
    }

    [Test]
    public async Task UntouchedPaymentOfACancelledOrderIsCancelledAtGoPay()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();

        await CancelOrderAsync(order);

        var cancellation = _cancellations.Should().ContainSingle().Subject;
        cancellation.PaymentId.Should().Be(PAYMENT_ID);
        cancellation.OrderId.Should().Be(order.Id);
        cancellation.Credentials.GoId.Should().Be(GO_ID);
        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Cancelled);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(Note(PAYMENT_ID, "Plugins.Payments.GoPay.Cancel.Cancelled", "state CANCELED"));
        Requests.Should().BeEmpty("the answer of GoPay to the cancellation is enough");
        Alerts.Should().BeEmpty();

        //a later signal about the cancelled payment writes no second note
        GoPayAnswers(payment, GoPayDefaults.PaymentState.CANCELED);
        await SyncAsync();
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();
    }

    [Test]
    public async Task UntouchedPaymentOfADeletedOrderIsCancelledAtGoPay()
    {
        //nopCommerce deletes an order without changing its status
        var (order, _) = await CreateOrderWithPaymentAsync();
        var stored = await ReloadOrderAsync(order.Id);
        await GetService<IOrderService>().DeleteOrderAsync(stored);

        await Context.Create<EventConsumer>().HandleEventAsync(new EntityDeletedEvent<Order>(stored));

        _cancellations.Should().ContainSingle().Which.PaymentId.Should().Be(PAYMENT_ID);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.CANCELED);
    }

    [Test]
    public async Task DeletedOrderOfAnotherPaymentMethodIsNotTouched()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");
        await CreatePaymentAsync(order);

        await Context.Create<EventConsumer>().HandleEventAsync(new EntityDeletedEvent<Order>(await ReloadOrderAsync(order.Id)));

        _cancellations.Should().BeEmpty();
    }

    [Test]
    public async Task PaymentOfTheOtherEnvironmentIsCancelledWithTheCredentialsItWasCreatedWith()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, isProduction: true);

        await CancelOrderAsync(order);

        var cancellation = _cancellations.Should().ContainSingle().Subject;
        cancellation.Credentials.IsProduction.Should().BeTrue();
        cancellation.Credentials.GoId.Should().Be(PRODUCTION_GO_ID);
    }

    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED)]
    public async Task PaymentThatIsNotUntouchedIsLeftAlone(string state)
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state: state);

        await CancelOrderAsync(order);

        _cancellations.Should().BeEmpty();
        Requests.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().BeEmpty();
    }

    [Test]
    public async Task PaidOrderWrittenOverByACancellationThatReadItBeforeIsNotedAndAlerted()
    {
        //nopCommerce's auto-cancel reads its orders first and cancels them one by one; the payment arrives in between
        var (order, payment) = await CreateOrderWithPaymentAsync();
        var read = await ReloadOrderAsync(order.Id);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        (await SyncAsync()).MarkedAsPaid.Should().BeTrue();

        await OrderProcessingService.CancelOrderAsync(read, false);
        await Context.Create<EventConsumer>().HandleEventAsync(new OrderStatusChangedEvent(await ReloadOrderAsync(order.Id), OrderStatus.Pending));

        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus.Should().Be(OrderStatus.Cancelled);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending, "nopCommerce has written over the paid order");
        _cancellations.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid", "state PAID"),
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Sync.State.Paid.OrderNotPayable", "state PAID"));
        var alert = Alerts.Should().ContainSingle().Subject;
        alert.Code.Should().Be(GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
        alert.Context.Order.Id.Should().Be(order.Id);
        alert.Context.GoPayPaymentId.Should().Be(PAYMENT_ID);
    }

    [Test]
    public async Task PaidOrderCancelledByTheMerchantIsNotAlerted()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync();

        await CancelOrderAsync(order);

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle();
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task OnlyTheUntouchedPaymentOfSeveralIsCancelled()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, state: GoPayDefaults.PaymentState.TIMEOUTED);
        await CreatePaymentAsync(order, SECOND_PAYMENT_ID);

        await CancelOrderAsync(order);

        _cancellations.Should().ContainSingle().Which.PaymentId.Should().Be(SECOND_PAYMENT_ID);
    }

    [Test]
    public async Task RefusalOfGoPayIsNotedAndTheRealStateIsRead()
    {
        //the customer started to pay a moment before the order was cancelled
        var (order, payment) = await CreateOrderWithPaymentAsync();
        _cancellationFailure = Conflict;
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);

        await FluentActions.Awaiting(() => CancelOrderAsync(order)).Should().NotThrowAsync();

        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Cancelled);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        Requests.Should().ContainSingle();
        var notes = await GetPaymentNotesAsync(order.Id);
        notes.Should().HaveCount(2);
        notes[1].Should().Be($"GoPay payment {PAYMENT_ID}: {Texts["Plugins.Payments.GoPay.Cancel.NotCancelled"]} GoPay: " +
            $"{Texts["Plugins.Payments.GoPay.Cancel.Refused"]} HTTP 409, CONFLICT, Payment can only be canceled in the CREATED state");
        LogEntries.Should().Contain(entry => entry.Level == "Warning" && entry.Message.Contains(PAYMENT_ID));
    }

    [Test]
    public async Task PaymentThatWasPaidMeanwhileAlertsThatMoneyCameForACancelledOrder()
    {
        var (order, payment) = await CreateOrderWithPaymentAsync();
        _cancellationFailure = Conflict;
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);

        await CancelOrderAsync(order);

        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus.Should().Be(OrderStatus.Cancelled);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.PAID_ORDER_CANCELLED);
    }

    [Test]
    public async Task GoPayThatDoesNotAnswerLeavesANoteAndTheOrderCancelled()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        _cancellationFailure = () => new GoPayApiException("GoPay did not answer DELETE /payments/300000001 within 10 seconds");

        await FluentActions.Awaiting(() => CancelOrderAsync(order)).Should().NotThrowAsync();

        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Cancelled);
        (await ReloadPaymentAsync()).State.Should().Be(GoPayDefaults.PaymentState.CREATED);
        Requests.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle().Which.Should()
            .Contain(Texts["Plugins.Payments.GoPay.Cancel.Failed"]).And.Contain("within 10 seconds");
    }

    [Test]
    public async Task RejectedCredentialsAreRecordedAndAlertedOnce()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        _cancellationFailure = () => new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Invalid credentials");
        GoPayAnswers(PAYMENT_ID, () => throw new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Invalid credentials"));

        await CancelOrderAsync(order);

        (await Get<GoPayAccountStateService>().AreCredentialsRejectedAsync(false, GO_ID)).Should().BeTrue();
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle().Which.Should().Contain("HTTP 401, UNAUTHORIZED, Invalid credentials");
    }

    [Test]
    public async Task PaymentWhoseCredentialsAreNoLongerStoredIsNotedAndNotCancelled()
    {
        var order = await CreateOrderAsync();
        await CreatePaymentAsync(order, goId: "8000000001");

        await CancelOrderAsync(order);

        _cancellations.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().ContainSingle().Which.Should().Contain(Texts["Plugins.Payments.GoPay.Cancel.NoCredentials"]);
    }

    [Test]
    public async Task ErrorInTheShopNeverReachesWhoeverCancelsTheOrder()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        _cancellationFailure = () => new InvalidOperationException("the database is away");

        await FluentActions.Awaiting(() => CancelOrderAsync(order)).Should().NotThrowAsync();

        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Cancelled);
        LogEntries.Should().Contain(entry => entry.Level == "Error" && entry.Message.Contains("the database is away"));
    }

    [Test]
    public async Task OrderOfAnotherPaymentMethodIsNotTouched()
    {
        var order = await CreateOrderAsync(paymentMethodSystemName: "Payments.CheckMoneyOrder");
        await CreatePaymentAsync(order);

        await CancelOrderAsync(order);

        _cancellations.Should().BeEmpty();
        (await GetPaymentNotesAsync(order.Id)).Should().BeEmpty();
    }

    [TestCase(OrderStatus.Processing)]
    [TestCase(OrderStatus.Complete)]
    public async Task OtherChangesOfTheOrderStatusCancelNothing(OrderStatus status)
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        var stored = await ReloadOrderAsync(order.Id);
        stored.OrderStatus = status;

        await Context.Create<EventConsumer>().HandleEventAsync(new OrderStatusChangedEvent(stored, OrderStatus.Pending));

        _cancellations.Should().BeEmpty();
    }

    [Test]
    public async Task CancellingNeverCancelsAnOrderItself()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();

        await Get<GoPayCancellationService>().CancelPaymentsAsync(await ReloadOrderAsync(order.Id));

        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Pending, "the plugin never cancels an order");
        (await Get<GoPayClaimService>().GetAsync(GoPayDefaults.GetNoteClaimKey(PAYMENT_ID, GoPayDefaults.PaymentState.CANCELED))).Should().BeOfType<GoPayClaim>();
    }
}

using AwesomeAssertions;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Directory;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Directory;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Refunds;

/// <summary>
/// Requesting a refund with nopCommerce's "Refund" and "Partial refund" buttons: what GoPay is asked for, what the merchant
/// is told, and that the order stays as it was until GoPay confirms the refund
/// </summary>
[TestFixture]
public class RefundRequestTests : RefundTest
{
    private static string Text(string name, params object[] arguments)
    {
        return string.Format(Texts[$"Plugins.Payments.GoPay.Refund.{name}"], arguments);
    }

    private async Task AssertNothingChangedAsync(int orderId, decimal refundedAmount = 0)
    {
        var stored = await ReloadOrderAsync(orderId);
        stored.PaymentStatus.Should().Be(refundedAmount == 0 ? PaymentStatus.Paid : PaymentStatus.PartiallyRefunded);
        stored.RefundedAmount.Should().Be(refundedAmount);
        EventRecorder.Refunds.Should().BeEmpty();
    }

    #region Accepted

    [Test]
    public async Task RefundButtonAsksGoPayForTheWholePaymentAndLeavesTheOrderAsItWas()
    {
        var (order, payment) = await CreatePaidOrderAsync();

        var click = await RefundAsync(order);

        RefundRequests.Should().ContainSingle();
        RefundRequests[0].PaymentId.Should().Be(PAYMENT_ID);
        RefundRequests[0].Amount.Should().Be(10000);
        RefundRequests[0].OrderId.Should().Be(order.Id);
        RefundRequests[0].Credentials.GoId.Should().Be(GO_ID);
        RefundRequests[0].Credentials.IsProduction.Should().BeFalse();

        click.Notice.Should().Be(Text("Accepted", "100.00 USD", REFUND_ID));
        click.Error.Should().BeNull("an accepted request is no error");
        await AssertNothingChangedAsync(order.Id);
        (await GetRefundRequestNotesAsync(order.Id)).Should().Equal(
            Note(PAYMENT_ID, "Plugins.Payments.GoPay.Refund.Note.Requested", RefundValues(REFUND_ID, "REQUESTED", 10000), REFUND_ID, "100.00 USD", "100.00 USD"));
        (await GetOrderNotesAsync(order.Id)).Should().NotContain(note => note.StartsWith("Unable to"));
        LogEntries.Should().BeEmpty();

        var refund = await ReloadRefundAsync();
        refund.State.Should().Be(GoPayDefaults.RefundState.REQUESTED);
        refund.Origin.Should().Be(GoPayRefundOrigin.Shop);
        refund.PaymentRecordId.Should().Be(payment.Id);
        refund.GoPayPaymentId.Should().Be(PAYMENT_ID);
        refund.OrderId.Should().Be(order.Id);
        refund.AmountInMinorUnits.Should().Be(10000);
        refund.CurrencyCode.Should().Be("USD");
        refund.OrderAmount.Should().Be(100);
        refund.BookedOnUtc.Should().BeNull();
        Alerts.Should().BeEmpty();
    }

    [Test]
    public async Task PartialRefundButtonAsksGoPayForThePart()
    {
        var (order, _) = await CreatePaidOrderAsync();

        var click = await PartiallyRefundAsync(order, 30.5M);

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(3050);
        click.Notice.Should().Be(Text("Accepted", "30.50 USD", REFUND_ID));
        await AssertNothingChangedAsync(order.Id);
        (await GetRefundRequestNotesAsync(order.Id)).Should().ContainSingle();
        (await GetOrderNotesAsync(order.Id)).Should().NotContain(note => note.StartsWith("Unable to"));
        LogEntries.Should().BeEmpty();
        (await ReloadRefundAsync()).OrderAmount.Should().Be(30.5M);
    }

    [Test]
    public async Task PartOfAPaymentInAnotherCurrencyIsConvertedWithTheRateOfThePaymentAndTheMerchantSeesBothAmounts()
    {
        var (order, _) = await CreatePaidOrderAsync(100M, "EUR", 0.9M);

        var message = await RequestAsync(order, 10M);

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(900);
        message.Should().Be(Text("Accepted.Converted", "10.00 USD", "9.00 EUR", REFUND_ID));
        var refund = await ReloadRefundAsync();
        refund.AmountInMinorUnits.Should().Be(900);
        refund.CurrencyCode.Should().Be("EUR");
        refund.OrderAmount.Should().Be(10);
    }

    [Test]
    public async Task FullRefundOfAPaymentInAnotherCurrencyReturnsExactlyTheChargedAmount()
    {
        var (order, payment) = await CreatePaidOrderAsync(10M, "EUR", 0.3333M);
        payment.AmountInMinorUnits.Should().Be(333);

        var message = await RequestAsync(order);

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(333);
        message.Should().Be(Text("Accepted.Converted", "10.00 USD", "3.33 EUR", REFUND_ID));
    }

    [Test]
    public async Task LastPartReturnsExactlyWhatIsLeftOfTheChargedAmount()
    {
        //10 USD charged as 3.33 EUR: two halves of 5 USD would be 1.67 EUR each, one cent more than was charged
        var (order, _) = await CreatePaidOrderAsync(10M, "EUR", 0.3333M);

        await RequestAsync(order, 5M);
        var message = await RequestAsync(order, 5M);

        RefundRequests.Select(request => request.Amount).Should().Equal(167, 166);
        message.Should().Be(Text("Accepted.Converted", "5.00 USD", "1.66 EUR", SECOND_REFUND_ID));
    }

    [Test]
    public async Task RefundButtonWhileAPartWaitsForGoPayAsksForTheRest()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RequestAsync(order, 30M);

        var message = (await RefundAsync(order)).Notice;

        RefundRequests.Select(request => request.Amount).Should().Equal(3000, 7000);
        message.Should().Be(Text("Accepted", "70.00 USD", SECOND_REFUND_ID));
        (await ReloadRefundAsync(SECOND_REFUND_ID)).OrderAmount.Should().Be(70);
    }

    [Test]
    public async Task RestOfAnOrderPartlyRefundedOfflineIsAllThatIsSentToGoPay()
    {
        //40 USD were returned another way: 60 USD are left of the order, although the whole payment is still at GoPay
        var (order, _) = await CreatePaidOrderAsync();
        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 40M);
        EventRecorder.Reset();

        var message = (await PartiallyRefundAsync(order, 60M)).Notice;

        RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(6000);
        message.Should().Be(Text("Accepted", "60.00 USD", REFUND_ID));
        await AssertNothingChangedAsync(order.Id, 40M);
    }

    [Test]
    public async Task RestAfterARefundAtGoPayAndAnOfflineRefundIsAllThatIsSentToGoPay()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await PartiallyRefundAsync(order, 30M);
        await SettleAsync();
        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 20M);

        await PartiallyRefundAsync(order, 50M);

        RefundRequests.Select(request => request.Amount).Should().Equal(3000, 5000);
    }

    [Test]
    public async Task PartIsNotRoundedToThePriceStepsOfTheCurrency()
    {
        //cash rounding is about prices: the merchant gets what was typed refunded
        var currencyService = GetService<ICurrencyService>();
        var currency = await currencyService.GetCurrencyByCodeAsync("USD");
        var roundingTypeId = currency.RoundingTypeId;
        try
        {
            currency.RoundingType = RoundingType.Rounding1;
            await currencyService.UpdateCurrencyAsync(currency);
            var (order, _) = await CreatePaidOrderAsync();

            var message = await RequestAsync(order, 30.5M);

            RefundRequests.Should().ContainSingle().Which.Amount.Should().Be(3050);
            message.Should().Be(Text("Accepted", "30.50 USD", REFUND_ID));
        }
        finally
        {
            currency.RoundingTypeId = roundingTypeId;
            await currencyService.UpdateCurrencyAsync(currency);
        }
    }

    [Test]
    public async Task RefundRecordedSinceNopCommerceReadTheOrderCountsAgainstWhatIsLeft()
    {
        //the admin page was opened, then the first refund was settled and recorded; the click comes with the order read before
        var (order, _) = await CreatePaidOrderAsync();
        await RequestAsync(order, 80M);
        var read = await ReloadOrderAsync(order.Id);
        await SettleAsync();

        var result = await Get<GoPayRefundService>().RequestAsync(new() { Order = read, AmountToRefund = 30M, IsPartialRefund = true });

        RefundRequests.Should().ContainSingle("GoPay was asked for the first refund only");
        result.Errors.Should().Equal(Text("Refused.OverTheRest", "30.00 USD", "20.00 USD", "0.00 USD"));
    }

    [Test]
    public async Task PaymentOfTheOtherEnvironmentIsRefundedWithTheCredentialsItWasCreatedWith()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, isProduction: true);
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        await SyncAsync();

        await RequestAsync(order);

        var request = RefundRequests.Should().ContainSingle().Subject;
        request.Credentials.IsProduction.Should().BeTrue();
        request.Credentials.GoId.Should().Be(PRODUCTION_GO_ID);
        request.Credentials.ClientSecret.Should().Be(PRODUCTION_CLIENT_SECRET);
    }

    [Test]
    public async Task RequestedRefundThatFailedAtGoPayNoLongerCountsAgainstWhatIsLeft()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RequestAsync(order, 80M);
        await SettleAsync(REFUND_ID, GoPayDefaults.RefundState.FAILED);

        var message = await RequestAsync(order, 80M);

        RefundRequests.Select(request => request.Amount).Should().Equal(8000, 8000);
        message.Should().Be(Text("Accepted", "80.00 USD", SECOND_REFUND_ID));
    }

    [Test]
    public async Task NopCommercesOwnRefundWithoutTheProxyGetsTheAcceptedRequestAsAnErrorAndLeavesTheOrderAsItWas()
    {
        //another plugin registered its order processing service after this one: nopCommerce calls the payment method itself
        var (order, _) = await CreatePaidOrderAsync();

        var errors = await GetService<IOrderProcessingService>().RefundAsync(await ReloadOrderAsync(order.Id));

        var message = errors.Should().ContainSingle().Subject;
        message.Should().Be(Text("Accepted", "100.00 USD", REFUND_ID));
        await AssertNothingChangedAsync(order.Id);
        (await GetOrderNotesAsync(order.Id)).Should().Contain($"{UNABLE_TO_REFUND_NOTE}{message}");
        (await GetRefundRequestNotesAsync(order.Id)).Should().ContainSingle();
    }

    [Test]
    public async Task NopCommercesChecksComeBeforeGoPayIsAsked()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 40M);
        var proxy = GoPayOrderProcessingProxy.Create(GetService<IOrderProcessingService>(), Context);

        //nopCommerce allows "Refund" only before any refund, and a part only up to what is left of the order
        var refund = async () => await proxy.RefundAsync(await ReloadOrderAsync(order.Id));
        var partOverTheRest = async () => await proxy.PartiallyRefundAsync(await ReloadOrderAsync(order.Id), 60.01M);

        await refund.Should().ThrowAsync<NopException>().WithMessage("Cannot do refund for order.");
        await partOverTheRest.Should().ThrowAsync<NopException>().WithMessage("Cannot do partial refund for order.");
        RefundRequests.Should().BeEmpty();
        Get<GoPayRefundNoticeService>().Take(order.Id).Should().BeEmpty();
    }

    #endregion

    #region Not requested

    [Test]
    public async Task PartOverWhatIsLeftAfterTheWaitingRefundsIsNotSentToGoPay()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RequestAsync(order, 60M);

        var message = (await PartiallyRefundAsync(order, 50M)).Error;

        RefundRequests.Should().ContainSingle("GoPay was asked for the first refund only");
        message.Should().Be(Text("Refused.OverTheRest", "50.00 USD", "40.00 USD", "60.00 USD"));
        await AssertNothingChangedAsync(order.Id);
    }

    [Test]
    public async Task NothingIsRequestedWhenEverythingWaitsForGoPayAlready()
    {
        var (order, _) = await CreatePaidOrderAsync();
        await RequestAsync(order);

        var message = (await RefundAsync(order)).Error;

        RefundRequests.Should().ContainSingle();
        message.Should().Be(Text("Refused.NothingLeft", "100.00 USD"));
    }

    [Test]
    public async Task OrderPaidByHandHasNoPaymentToRefund()
    {
        var (order, _) = await CreateOrderWithPaymentAsync();
        await OrderProcessingService.MarkOrderAsPaidAsync(await ReloadOrderAsync(order.Id));

        var message = (await RefundAsync(order)).Error;

        RefundRequests.Should().BeEmpty();
        message.Should().Be(Text("Refused.NoPayment"));
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Paid);
    }

    [Test]
    public async Task PaymentWhoseCredentialsAreNoLongerStoredIsNotRefunded()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, goId: "8000000001");
        GoPayAnswers(payment, GoPayDefaults.PaymentState.PAID);
        var stored = await ReloadOrderAsync(order.Id);
        stored.CaptureTransactionId = PAYMENT_ID;
        await OrderProcessingService.MarkOrderAsPaidAsync(stored);

        var message = await RequestAsync(order);

        RefundRequests.Should().BeEmpty();
        message.Should().Be(Text("Refused.CredentialsMissing", "test", "8000000001"));
    }

    [Test]
    public async Task SecondClickWhileTheFirstRequestWaitsForGoPaySendsNothing()
    {
        var (order, _) = await CreatePaidOrderAsync();
        string secondMessage = null;
        Client.Setup(client => client.CreateRefundAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<long>(), It.IsAny<int?>()))
            .Returns(async (GoPayCredentials credentials, string paymentId, long amount, int? orderId) =>
            {
                RefundRequests.Add((credentials, paymentId, amount, orderId));
                secondMessage ??= await RequestAsync(order, 30M);

                return GoPayHasRefund(REFUND_ID, amount, GoPayDefaults.RefundState.REQUESTED, paymentId);
            });

        var message = await RequestAsync(order, 30M);

        RefundRequests.Should().ContainSingle();
        message.Should().Be(Text("Accepted", "30.00 USD", REFUND_ID));
        secondMessage.Should().Be(Text("Refused.InProgress"));
        (await Claims.Table.AnyAsync(claim => claim.ClaimKey == GoPayDefaults.GetRefundRequestClaimKey(order.Id))).Should().BeFalse("it is held only while GoPay is asked");
    }

    [Test]
    public async Task RequestThatFailedDoesNotStandInTheWayOfTheNextOne()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new InvalidOperationException("the database is away");
        await RequestAsync(order, 30M);
        RefundRequestFailure = null;

        var message = await RequestAsync(order, 30M);

        message.Should().Be(Text("Accepted", "30.00 USD", REFUND_ID));
    }

    #endregion

    #region Refused by GoPay

    private static GoPayApiException Conflict()
    {
        return new GoPayApiException("GoPay answered HTTP 409", 409, "CONFLICT", "Refund not allowed", "in the current state");
    }

    [Test]
    public async Task RefusedPartIsExplainedWithTheCardRuleAndGoPaysOwnWords()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = Conflict;

        var message = (await PartiallyRefundAsync(order, 10M)).Error;

        message.Should().Be(Text("Refused.Part", "HTTP 409, CONFLICT, Refund not allowed, in the current state"));
        message.Should().Contain("refund the order in full, or try the partial refund later");
        await AssertNothingChangedAsync(order.Id);
        (await ReloadRefundAsync()).Should().BeNull();
        (await GetOrderNotesAsync(order.Id)).Should().Contain($"{UNABLE_TO_PARTIALLY_REFUND_NOTE}{message}");
        LogEntries.Should().Contain(("Error", $"[GoPay] Unable to partially refund order {order.Id}. {message}"));
    }

    [Test]
    public async Task RefusedFullRefundIsExplainedWithTheAmountLeftAtGoPay()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = Conflict;

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Refused.Amount", "HTTP 409, CONFLICT, Refund not allowed, in the current state"));
        await AssertNothingChangedAsync(order.Id);
    }

    [Test]
    public async Task RefusalForAPaymentThatIsNotInARefundableStateSaysSo()
    {
        var (order, payment) = await CreatePaidOrderAsync();
        payment.State = GoPayDefaults.PaymentState.REFUNDED;
        await Get<GoPayPaymentRecordService>().UpdateAsync(payment);
        RefundRequestFailure = Conflict;

        var message = await RequestAsync(order, 10M);

        message.Should().Be(Text("Refused.State", "HTTP 409, CONFLICT, Refund not allowed, in the current state"));
    }

    [Test]
    public async Task OtherRefusalIsPassedOnWithGoPaysOwnWords()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay answered HTTP 403", 403, "FORBIDDEN", "Operation not allowed");

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Refused.GoPayError", "HTTP 403, FORBIDDEN, Operation not allowed"));
        await AssertNothingChangedAsync(order.Id);
    }

    [Test]
    public async Task ErrorOnGoPaysSideIsNotToldAsARefusal()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay answered HTTP 502", 502, "BAD_GATEWAY", "Something failed");

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Failed.Unclear", "HTTP 502, BAD_GATEWAY, Something failed"));
        await AssertNothingChangedAsync(order.Id);
        (await ReloadRefundAsync()).Should().BeNull();
    }

    [Test]
    public async Task AcceptedRequestWhoseAnswerCannotBeReadIsNotToldAsARefusal()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay's answer could not be read: it has no refund identifier", 201);

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Failed.Unclear", "GoPay's answer could not be read: it has no refund identifier"));
        await AssertNothingChangedAsync(order.Id);
    }

    [Test]
    public async Task NoAnswerTellsTheMerchantNotToRepeatTheRequestBlindly()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay did not answer POST /payments/300000001/refunds within 10 seconds");

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Failed.NoAnswer", "GoPay did not answer POST /payments/300000001/refunds within 10 seconds"));
        await AssertNothingChangedAsync(order.Id);
        (await ReloadRefundAsync()).Should().BeNull();
    }

    [Test]
    public async Task RejectedCredentialsAreMarkedAndAlertedOnce()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new GoPayApiException("GoPay answered HTTP 401", 401, "UNAUTHORIZED", "Invalid credentials");

        var message = (await RefundAsync(order)).Error;
        await RefundAsync(order);

        message.Should().Be(Text("Refused.CredentialsRejected", "test", GO_ID, "HTTP 401, UNAUTHORIZED, Invalid credentials"));
        (await Get<GoPayAccountStateService>().AreCredentialsRejectedAsync(false, GO_ID)).Should().BeTrue();
        Alerts.Should().ContainSingle().Which.Code.Should().Be(GoPayDefaults.AlertCode.CREDENTIALS_REJECTED);
        await AssertNothingChangedAsync(order.Id);
    }

    [Test]
    public async Task ErrorInTheShopIsToldAndNeverThrown()
    {
        var (order, _) = await CreatePaidOrderAsync();
        RefundRequestFailure = () => new InvalidOperationException("the database is away");

        var message = (await RefundAsync(order)).Error;

        message.Should().Be(Text("Failed.Error", "the database is away"));
        LogEntries.Should().Contain(entry => entry.Level == "Error" && entry.Message.Contains("the database is away"));
        await AssertNothingChangedAsync(order.Id);
    }

    #endregion

    #region Offline buttons

    [Test]
    public async Task OfflineButtonsNeverContactGoPay()
    {
        var (order, _) = await CreatePaidOrderAsync();

        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 40M);
        await OrderProcessingService.PartiallyRefundOfflineAsync(await ReloadOrderAsync(order.Id), 60M);

        var (second, _) = await CreateOrderWithPaymentAsync(SECOND_PAYMENT_ID);
        await OrderProcessingService.MarkOrderAsPaidAsync(await ReloadOrderAsync(second.Id));
        await OrderProcessingService.RefundOfflineAsync(await ReloadOrderAsync(second.Id));

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Refunded);
        (await ReloadOrderAsync(second.Id)).PaymentStatus.Should().Be(PaymentStatus.Refunded);
        RefundRequests.Should().BeEmpty();
        RefundListRequests.Should().BeEmpty();
        Requests.Should().BeEmpty();
        Client.Verify(client => client.CancelPaymentAsync(It.IsAny<GoPayCredentials>(), It.IsAny<string>(), It.IsAny<int?>()), Times.Never);
    }

    #endregion
}

using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain.Logging;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using Nop.Services.Orders;
using Nop.Services.Payments;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.EndToEnd;

/// <summary>
/// Where one part of the plugin hands over to another, with the real parts on both sides: what payment creation stores
/// against what the status check compares, a status check that could not be made against the notification, the pages
/// and the schedule task, and rejected credentials noticed by one part and known to the others
/// </summary>
[TestFixture]
public class SeamTests : EndToEndTest
{
    #region What payment creation stores is what the status check compares

    private static IEnumerable<TestCaseData> OrderNumbers()
    {
        yield return new TestCaseData("2026-000123", "2026-000123").SetName("{m}(plain)");
        yield return new TestCaseData("  N 7 / A  ", "N 7 / A").SetName("{m}(spaces around)");
        yield return new TestCaseData("Objednávka č. 15/2026 – žluťoučký kůň", "Objednávka č. 15/2026 – žluťoučký kůň").SetName("{m}(not ASCII)");
        yield return new TestCaseData(new string('9', 200), new string('9', 128)).SetName("{m}(longer than GoPay takes)");
        yield return new TestCaseData($"{new string('A', 127)} BBBB", new string('A', 127)).SetName("{m}(cut at a space)");
        yield return new TestCaseData(new string('7', 128), new string('7', 128)).SetName("{m}(as long as GoPay takes)");
        yield return new TestCaseData("ab-CD-ef", "ab-CD-ef").SetName("{m}(mixed case)");
        yield return new TestCaseData(string.Empty, null).SetName("{m}(none: the order identifier)");
    }

    [TestCaseSource(nameof(OrderNumbers))]
    public async Task PaymentOfAnyOrderNumberIsAcceptedByTheStatusCheck(string customOrderNumber, string sentOrderNumber)
    {
        var order = await CreateOrderAsync(42.50M);
        order.CustomOrderNumber = customOrderNumber;
        await GetService<IOrderService>().UpdateOrderAsync(order);
        sentOrderNumber ??= order.Id.ToString();

        var start = await NewRequest().Get<GoPayPaymentService>().StartAsync(order);

        start.Success.Should().BeTrue();
        var goPayPayment = GoPay.Payments.Should().ContainSingle().Subject;
        goPayPayment.OrderNumber.Should().Be(sentOrderNumber);
        goPayPayment.OrderNumber.Length.Should().BeLessThanOrEqualTo(GoPayDefaults.OrderNumberLength);
        var payment = (await GetPaymentsAsync(order.Id)).Should().ContainSingle().Subject;
        payment.OrderNumber.Should().Be(sentOrderNumber, "the record keeps what was sent to GoPay");
        payment.AmountInMinorUnits.Should().Be(goPayPayment.Amount).And.Be(4250);
        payment.CurrencyCode.Should().Be(goPayPayment.Currency).And.Be("USD");

        //GoPay answers with what it was sent: the status check takes the payment as the one of this order
        GoPay.Pay(payment.GoPayPaymentId);
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await GetAlertsAsync()).Should().BeEmpty("no payment-mismatch");
    }

    [Test]
    public async Task PaymentInTheFallbackCurrencyIsAcceptedByTheStatusCheck()
    {
        //the shop accepts EUR only and charges it for every other currency, at its own rate of this moment
        var settings = await NewRequest().Get<GoPaySettingsProvider>().GetSettingsAsync(0);
        settings.AcceptedCurrencyCodes = ["EUR"];
        settings.UnacceptedCurrencyBehavior = UnacceptedCurrencyBehavior.ChargeFallbackCurrency;
        settings.FallbackCurrencyCode = "EUR";
        await SaveSettingsAsync(settings);
        var order = await CreateOrderAsync(199.99M, "GBP", 0.75M);
        var charge = await NewRequest().Get<GoPayCurrencyService>().GetOrderChargeAsync(order, settings);
        charge.IsFallbackCurrency.Should().BeTrue();
        charge.CurrencyCode.Should().Be("EUR");

        (await NewRequest().Get<GoPayPaymentService>().StartAsync(order)).Success.Should().BeTrue();

        var goPayPayment = GoPay.Payments.Should().ContainSingle().Subject;
        goPayPayment.Currency.Should().Be("EUR");
        goPayPayment.Amount.Should().Be(charge.AmountInMinorUnits);
        var payment = (await GetPaymentsAsync(order.Id)).Single();
        payment.Rate.Should().Be(charge.Rate);

        GoPay.Pay(payment.GoPayPaymentId);
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task PaymentGoPayReportsWithAnotherAmountIsStillRefused()
    {
        //the comparison is alive: the tests above do not pass because nothing is compared
        var order = await CreateOrderAsync(42.50M);
        (await NewRequest().Get<GoPayPaymentService>().StartAsync(order)).Success.Should().BeTrue();
        var goPayPayment = GoPay.Payments.Single();
        goPayPayment.Amount += 1;

        GoPay.Pay(goPayPayment.Id);
        (await NotifyAsync(goPayPayment.Id)).Should().Be(StatusCodes.Status200OK, "a refusal to act will not change by another call");

        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await GetAlertsAsync()).Should().ContainSingle().Which.ShortMessage.Should().StartWith("GoPay alert [payment-mismatch]: ");
        ShouldBePage(await ReturnAsync(goPayPayment.Id), PaymentResultPage.Verifying).CanPayAgain.Should().BeFalse();
    }

    #endregion

    #region Another request holds the right to mark the order as paid

    [Test]
    public async Task PaidPaymentWaitsWhileAnotherRequestIsMarkingTheOrderAndNothingIsChargedTwice()
    {
        var order = await PlaceOrderAsync();
        await PostProcessPaymentAsync(order);
        var payment = (await GetPaymentsAsync(order.Id)).Single();

        //another request got the right to mark the order as paid and has not finished
        var claimKey = GoPayDefaults.GetPaidClaimKey(order.Id);
        (await NewRequest().Get<GoPayClaimService>().TryClaimAsync(claimKey, order.Id)).Should().BeTrue();
        GoPay.Pay(payment.GoPayPaymentId);

        //the notification asks GoPay to call again
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status503ServiceUnavailable);

        //the customer who returns is told that the payment is being verified, and cannot pay once more
        var verifying = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);
        verifying.OrderId.Should().Be(order.Id);
        verifying.CanPayAgain.Should().BeFalse();
        ShouldBePage(await PayAgainAsync(order.Id), PaymentResultPage.Verifying);
        ShouldBePage(await OpenPaymentFailedAsync(order.Id), PaymentResultPage.Verifying);
        (await GetService<IPaymentService>().CanRePostProcessPaymentAsync(await ReloadOrderAsync(order.Id))).Should().BeFalse();
        GoPay.Payments.Should().ContainSingle("no second payment is created while the first one is paid");

        //the schedule task keeps the event for its next run and does not fail
        await RunEventLogTaskAsync();
        (await GetEventsAsync()).Should().ContainSingle().Which.ProcessedOnUtc.Should().BeNull();

        var stored = await ReloadOrderAsync(order.Id);
        stored.PaymentStatus.Should().Be(PaymentStatus.Pending);
        EventRecorder.PaidOrderIds.Should().BeEmpty();
        (await GetPaymentsAsync(order.Id)).Single().State.Should().Be(GoPayDefaults.PaymentState.PAID, "what GoPay reports is stored");

        //the other request never finishes (its process died): once its claim is old enough, the next signal takes it over
        var claims = GetService<IRepository<GoPayClaim>>();
        var claim = await claims.Table.SingleAsync(stale => stale.ClaimKey == claimKey);
        claim.CreatedOnUtc = DateTime.UtcNow - GoPayDefaults.StaleClaimAge - TimeSpan.FromMinutes(1);
        await claims.UpdateAsync(claim, false);

        await RunEventLogTaskAsync();

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await GetEventsAsync()).Should().ContainSingle().Which.ProcessedOnUtc.Should().NotBeNull();
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);
        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);
        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
    }

    #endregion

    #region A status check that can never be made

    private static async Task ReceivedAsync(GoPayEvent goPayEvent, TimeSpan ago)
    {
        goPayEvent.ReceivedOnUtc = DateTime.UtcNow - ago;
        await GetService<IRepository<GoPayEvent>>().UpdateAsync(goPayEvent, false);
    }

    private static async Task<IList<Log>> GetGivenUpEntriesAsync()
    {
        return (await GetLogAsync()).Where(log => log.ShortMessage.StartsWith("Payments.GoPay: The event ", StringComparison.Ordinal)).ToList();
    }

    [Test]
    public async Task EventOfAPaymentGoPayDoesNotKnowIsTriedForADayAndThenGivenUp()
    {
        var order = await PlaceOrderAsync();
        await PostProcessPaymentAsync(order);
        var payment = (await GetPaymentsAsync(order.Id)).Single();
        GoPay.Pay(payment.GoPayPaymentId);
        GoPay.Forget(payment.GoPayPaymentId);

        //GoPay answers 404 for the payment: another notification would end the same way, so GoPay is not asked to repeat it;
        //the event stays for the next run
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status200OK);
        await RunEventLogTaskAsync();
        await RunEventLogTaskAsync();

        var goPayEvent = (await GetEventsAsync()).Should().ContainSingle().Subject;
        goPayEvent.ProcessedOnUtc.Should().BeNull();
        GoPay.CountStatusRequests(payment.GoPayPaymentId).Should().Be(3, "the notification and each run asked GoPay");
        (await GetGivenUpEntriesAsync()).Should().BeEmpty();

        //a day later the event is given up, with one entry in the system log
        await ReceivedAsync(goPayEvent, GoPayDefaults.UnprocessableEventAge + TimeSpan.FromMinutes(1));
        await RunEventLogTaskAsync();

        (await GetEventsAsync()).Single().ProcessedOnUtc.Should().NotBeNull();
        var entry = (await GetGivenUpEntriesAsync()).Should().ContainSingle().Subject;
        entry.LogLevel.Should().Be(LogLevel.Warning);
        entry.ShortMessage.Should().Contain(goPayEvent.EventId).And.Contain(payment.GoPayPaymentId).And.Contain("HTTP 404, NOT_FOUND");

        //and the following runs ask GoPay about the payment no more
        var statusRequests = GoPay.CountStatusRequests(payment.GoPayPaymentId);
        await RunEventLogTaskAsync();
        await RunEventLogTaskAsync();

        GoPay.CountStatusRequests(payment.GoPayPaymentId).Should().Be(statusRequests);
        (await GetGivenUpEntriesAsync()).Should().ContainSingle();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
        (await GetAlertsAsync()).Should().BeEmpty();
    }

    [Test]
    public async Task EventOfAPaymentWhoseCredentialsAreGoneIsTriedForADayAndThenGivenUp()
    {
        var firstOrder = await CreateOrderAsync();
        var secondOrder = await CreateOrderAsync();
        (await NewRequest().Get<GoPayPaymentService>().StartAsync(firstOrder)).Success.Should().BeTrue();
        (await NewRequest().Get<GoPayPaymentService>().StartAsync(secondOrder)).Success.Should().BeTrue();
        var first = (await GetPaymentsAsync(firstOrder.Id)).Single();
        var second = (await GetPaymentsAsync(secondOrder.Id)).Single();

        //events about both payments were stored, one more than a day ago, and could not be processed then
        var eventRecordService = NewRequest().Get<GoPayEventRecordService>();
        foreach (var (eventId, payment, receivedAgo) in new[]
                 {
                     ("01OLD", first, GoPayDefaults.UnprocessableEventAge + TimeSpan.FromHours(1)),
                     ("01YOUNG", second, TimeSpan.FromHours(1))
                 })
        {
            (await eventRecordService.TryInsertAsync(new GoPayEvent
            {
                EventId = eventId,
                Type = GoPayDefaults.EventType.PAYMENTS_PAID,
                OccurredOnUtc = DateTime.UtcNow - receivedAgo,
                GoPayPaymentId = payment.GoPayPaymentId,
                Source = GoPayEventSource.EventLog,
                IsProduction = false,
                GoId = GO_ID,
                ReceivedOnUtc = DateTime.UtcNow - receivedAgo
            })).Should().BeTrue();
        }

        //the merchant replaced the GoID: the credentials the payments were created with are no longer stored
        var settings = await NewRequest().Get<GoPaySettingsProvider>().GetSettingsAsync(0);
        settings.TestGoId = "8111111111";
        await SaveSettingsAsync(settings);
        var requests = GoPay.Requests.Count;

        await RunEventLogTaskAsync();

        var events = await GetEventsAsync();
        events.Single(goPayEvent => goPayEvent.EventId == "01OLD").ProcessedOnUtc.Should().NotBeNull("given up");
        events.Single(goPayEvent => goPayEvent.EventId == "01YOUNG").ProcessedOnUtc.Should().BeNull("tried again by the next run");
        var entry = (await GetGivenUpEntriesAsync()).Should().ContainSingle().Subject;
        entry.ShortMessage.Should().Contain("01OLD").And.Contain(first.GoPayPaymentId).And.Contain(GO_ID);
        GoPay.CountStatusRequests(first.GoPayPaymentId).Should().Be(0, "there is nothing to ask GoPay with");
        GoPay.CountStatusRequests(second.GoPayPaymentId).Should().Be(0);
        GoPay.Requests.Skip(requests).Should().OnlyContain(request => !request.Path.Contains(GO_ID), "the removed account is not read");

        await RunEventLogTaskAsync();

        (await GetGivenUpEntriesAsync()).Should().ContainSingle("an event is given up once");
        (await ReloadOrderAsync(firstOrder.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    #endregion

    #region Rejected credentials are alerted once, whoever notices them

    [Test]
    public async Task CredentialsRejectedAtAStatusCheckAreAlertedOnceAndTheTaskLeavesTheAccountAlone()
    {
        var order = await PlaceOrderAsync();
        await PostProcessPaymentAsync(order);
        var payment = (await GetPaymentsAsync(order.Id)).Single();
        GoPay.Pay(payment.GoPayPaymentId);
        GoPay.RejectCredentials = true;

        //every signal meets the rejection
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status503ServiceUnavailable);
        (await NotifyAsync(payment.GoPayPaymentId)).Should().Be(StatusCodes.Status503ServiceUnavailable);
        ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);

        var alert = (await GetAlertsAsync()).Should().ContainSingle("the merchant is alerted when the credentials stop being accepted").Subject;
        alert.ShortMessage.Should().StartWith("GoPay alert [credentials-rejected]: ")
            .And.EndWith(" GoPay: HTTP 401, UNAUTHORIZED, Invalid client_id or client_secret");
        (await IsOfferedAsync(await CreateCartAsync(10M))).Should().BeFalse("the option leaves the checkout");

        //the schedule task does not ask GoPay with credentials known to be rejected, does not alert and does not fail
        var requests = GoPay.Requests.Count;
        await RunEventLogTaskAsync();
        await RunEventLogTaskAsync();

        GoPay.Requests.Should().HaveCount(requests);
        (await GetAlertsAsync()).Should().ContainSingle();
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);

        //the merchant saves the configuration page with working credentials: GoPay accepts them
        GoPay.RejectCredentials = false;
        await NewRequest().Get<GoPayAccountStateService>().SetCredentialsAcceptedAsync(false, GO_ID, GoPayDefaults.Scopes);

        await RunEventLogTaskAsync();

        await ShouldBePaidOnceAsync(order, payment.GoPayPaymentId);
        (await IsOfferedAsync(await CreateCartAsync(10M))).Should().BeTrue();
        (await GetAlertsAsync()).Should().ContainSingle();
    }

    [Test]
    public async Task CredentialsRejectedAtTheEventLogAreAlertedOnceAndKnownToPaymentCreation()
    {
        var order = await PlaceOrderAsync();
        GoPay.RejectCredentials = true;

        //the run that meets the rejection fails, so that nopCommerce shows it; the later ones leave the account alone
        await FluentActions.Awaiting(RunEventLogTaskAsync).Should().ThrowAsync<NopException>();
        var requests = GoPay.Requests.Count;
        await RunEventLogTaskAsync();

        GoPay.Requests.Should().HaveCount(requests);
        (await GetAlertsAsync()).Should().ContainSingle().Which.ShortMessage.Should().StartWith("GoPay alert [credentials-rejected]: ");
        (await IsOfferedAsync(await CreateCartAsync(10M))).Should().BeFalse();

        //the order placed just before still tries to create its payment: its note, and no second alert
        (await PostProcessPaymentAsync(order)).Should().Be(GetFailedPageUrl(order.Id));

        (await GetAlertsAsync()).Should().ContainSingle();
        var failedSentence = GoPayLocaleService.LoadResources("en")["Plugins.Payments.GoPay.Payment.Failed.CredentialsRejected"];
        (await GetOrderNotesAsync(order.Id)).Should().ContainSingle(note => note.StartsWith(failedSentence));
    }

    #endregion
}

using System.Reflection;
using AwesomeAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using Newtonsoft.Json;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Configuration;
using Nop.Services.Payments;
using Nop.Web.Controllers;
using Nop.Web.Framework.Mvc.Filters;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Public;

/// <summary>
/// The return from the gateway (spec 4.4): the page or the redirect chosen for what the status check finds
/// </summary>
[TestFixture]
public class ReturnTests : PublicTest
{
    #region The table of spec 4.4

    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN, false, PaymentResultPage.Waiting, null)]
    [TestCase(GoPayDefaults.PaymentState.CREATED, false, PaymentResultPage.NotCompleted, "ContinuePaying")]
    [TestCase(GoPayDefaults.PaymentState.CANCELED, false, PaymentResultPage.Cancelled, "PayAgain")]
    [TestCase(GoPayDefaults.PaymentState.CANCELED, true, PaymentResultPage.Failed, "PayAgain")]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED, false, PaymentResultPage.TimedOut, "PayAgain")]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED, true, PaymentResultPage.TimedOut, "PayAgain")]
    [TestCase(GoPayDefaults.PaymentState.AUTHORIZED, false, PaymentResultPage.Verifying, null)]
    [TestCase(GoPayDefaults.PaymentState.REFUNDED, false, PaymentResultPage.Verifying, null)]
    [TestCase(GoPayDefaults.PaymentState.PARTIALLY_REFUNDED, false, PaymentResultPage.Verifying, null)]
    [TestCase("A_STATE_ADDED_LATER", false, PaymentResultPage.Verifying, null)]
    [TestCase("", false, PaymentResultPage.Verifying, null)]
    [TestCase(null, false, PaymentResultPage.Verifying, null)]
    public async Task EachStateOfAnUnpaidOrderHasItsPage(string state, bool chargeFailed, PaymentResultPage page, string payAgainTextName)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, state, chargeFailed);

        var result = await ReturnAsync(payment.GoPayPaymentId);

        var model = ShouldBePage(result, page);
        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, payAgainTextName);
        (await ReloadOrderAsync(order.Id)).PaymentStatus.Should().Be(PaymentStatus.Pending);
    }

    [Test]
    public async Task PaidPaymentLeadsToTheOrderCompletedPageOfNopCommerce()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID);

        var result = await ReturnAsync(payment.GoPayPaymentId);

        ShouldBeOrderCompletedPage(result, order);
    }

    [Test]
    public async Task StateIsComparedWithoutRegardToCase()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, "Timeouted");

        ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.TimedOut);
    }

    #endregion

    #region The return is never trusted

    [Test]
    public async Task ReturnOnlyTriggersTheStatusCheck()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);

        await ReturnAsync($" {payment.GoPayPaymentId} ");

        StatusChecks.Should().Equal((payment.GoPayPaymentId, GoPayDefaults.SignalSource.RETURN));
        typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.Return)).GetParameters().Select(parameter => parameter.Name)
            .Should().Equal(new[] { "id" }, "nothing but the payment identifier is read from the return address");
    }

    [Test]
    public async Task StoredStateIsNotShownWhenGoPayCannotBeAsked()
    {
        //the shop has "cancelled" stored for the payment, but only GoPay's answer of this moment decides the page
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, GoPayDefaults.PaymentState.CANCELED);
        GoPayCannotBeAsked(payment);

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task PaidPaymentWhoseOrderIsBeingMarkedByAnotherRequestShowsTheVerifyingPage()
    {
        //the return and the notification arrived together and the other one is still at work: the order is not paid yet
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReportsPaidWhileAnotherRequestIsMarkingTheOrder(payment);

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task PaidPaymentWhoseOrderWasMarkedMeanwhileLeadsToTheOrderCompletedPage()
    {
        //the other request finished right after the status check gave up waiting for it
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReportsPaidWhileAnotherRequestIsMarkingTheOrder(payment);
        await ChangeOrderAsync(order, paid => paid.PaymentStatus = PaymentStatus.Paid);

        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);
    }

    [TestCase(GoPaySyncFailure.CredentialsMissing)]
    [TestCase(GoPaySyncFailure.CredentialsRejected)]
    [TestCase(GoPaySyncFailure.NoAnswer)]
    [TestCase(GoPaySyncFailure.GoPayError)]
    [TestCase(GoPaySyncFailure.PaymentNotFound)]
    [TestCase(GoPaySyncFailure.EffectInProgress)]
    [TestCase(GoPaySyncFailure.Error)]
    public async Task CheckThatWasNotMadeShowsTheVerifyingPageWhateverTheReason(GoPaySyncFailure failure)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .ReturnsAsync(new GoPaySyncResult { Outcome = GoPaySyncOutcome.NotChecked, Failure = failure, Payment = payment, Order = order });

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task AnswerThePluginRefusedToActOnShowsTheVerifyingPage()
    {
        //for example the amount GoPay reports is not the amount of the payment the shop created
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID, outcome: GoPaySyncOutcome.Refused);

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying);

        ShouldOfferPayingAgain(model, null);
    }

    #endregion

    #region Unknown payment, other visitor, other store

    [TestCase("3999999999")]
    [TestCase("not-a-payment")]
    public async Task UnknownPaymentLeadsToTheHomePage(string id)
    {
        ShouldBeHomePage(await ReturnAsync(id));

        StatusChecks.Should().Equal((id, GoPayDefaults.SignalSource.RETURN));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public async Task ReturnWithoutAPaymentIdentifierLeadsToTheHomePage(string id)
    {
        ShouldBeHomePage(await ReturnAsync(id));

        StatusChecks.Should().BeEmpty();
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    public async Task VisitorWhoIsNotTheCustomerOfTheOrderGetsTheNeutralPageAfterTheStatusCheck(string state)
    {
        var order = await CreateOrderAsync(customer: await GetOtherCustomerAsync());
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, state);

        var result = await ReturnAsync(payment.GoPayPaymentId);

        ShouldSayNothingAboutTheOrder(ShouldBePage(result, PaymentResultPage.ThankYou));
        StatusChecks.Should().Equal((payment.GoPayPaymentId, GoPayDefaults.SignalSource.RETURN));
        JsonConvert.SerializeObject(((ViewResult)result).Model).Should().NotContain(order.CustomOrderNumber).And.NotContain(payment.GoPayPaymentId);
    }

    [Test]
    public async Task NeutralPageIsTheSameWhenGoPayCannotBeAskedOrTheOrderIsCancelledOrDeleted()
    {
        //nothing about the order can be told apart by a stranger who knows a payment identifier
        var customer = await GetOtherCustomerAsync();
        var unreachable = await CreatePaymentAsync(await CreateOrderAsync(customer: customer));
        GoPayCannotBeAsked(unreachable);
        var cancelledOrder = await CreateOrderAsync(customer: customer);
        await ChangeOrderAsync(cancelledOrder, order => order.OrderStatus = OrderStatus.Cancelled);
        var cancelled = await CreatePaymentAsync(cancelledOrder);
        GoPayReports(cancelled, GoPayDefaults.PaymentState.PAID);
        var deletedOrder = await CreateOrderAsync(customer: customer);
        await ChangeOrderAsync(deletedOrder, order => order.Deleted = true);
        var deleted = await CreatePaymentAsync(deletedOrder);
        GoPayReports(deleted, GoPayDefaults.PaymentState.CANCELED);

        foreach (var payment in new[] { unreachable, cancelled, deleted })
            ShouldSayNothingAboutTheOrder(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.ThankYou));
    }

    [TestCase(GoPayDefaults.PaymentState.PAID)]
    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    public async Task CustomerInAnotherStoreGetsTheNeutralPageAfterTheStatusCheck(string state)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, state);
        VisitAnotherStore();

        var result = await ReturnAsync(payment.GoPayPaymentId);

        ShouldSayNothingAboutTheOrder(ShouldBePage(result, PaymentResultPage.ThankYou));
        StatusChecks.Should().ContainSingle();
    }

    #endregion

    #region Order cancelled, deleted or paid in the meantime

    [TestCase(GoPayDefaults.PaymentState.CREATED)]
    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN)]
    public async Task CancelledOrderThatIsNotPaidShowsThatItWasCancelledAndCannotBePaid(string state)
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, state);

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.OrderCancelled);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
    }

    [Test]
    public async Task CancelledOrderWhoseStateCannotBeFoundOutShowsThatItWasCancelled()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);
        var payment = await CreatePaymentAsync(order);
        GoPayCannotBeAsked(payment);

        ShouldOfferPayingAgain(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.OrderCancelled), null);
    }

    [Test]
    public async Task CancelledOrderThatGoPayReportsPaidSaysThatTheShopWillGetInTouch()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, cancelled => cancelled.OrderStatus = OrderStatus.Cancelled);
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID);

        var model = ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.OrderCancelledPaid);

        ShouldShowOrder(model, order);
        ShouldOfferPayingAgain(model, null);
        model.Text.Should().Contain("get in touch");
        (await ReloadOrderAsync(order.Id)).OrderStatus.Should().Be(OrderStatus.Cancelled);
    }

    [Test]
    public async Task DeletedOrderLeadsItsCustomerToTheHomePage()
    {
        var order = await CreateOrderAsync();
        await ChangeOrderAsync(order, deleted => deleted.Deleted = true);
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);

        ShouldBeHomePage(await ReturnAsync(payment.GoPayPaymentId));
    }

    [TestCase(GoPayDefaults.PaymentState.CANCELED)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED)]
    [TestCase(null)]
    public async Task ReturnOfAnOlderPaymentOfAnOrderPaidMeanwhileLeadsToTheOrderCompletedPage(string state)
    {
        //the order was paid by another payment; nothing is offered to pay
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAID);
        await ChangeOrderAsync(order, paid => paid.PaymentStatus = PaymentStatus.Paid);
        if (state is null)
            GoPayCannotBeAsked(payment);
        else
            GoPayReports(payment, state);

        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);
    }

    #endregion

    #region Paying again from the pages

    [Test]
    public async Task PagesOfferPayingAgainAlsoWhenNopCommerceDoesNotAllowRePostingPayments()
    {
        //the setting governs only the "Retry payment" button of nopCommerce's order page
        var settingService = GetService<ISettingService>();
        var paymentSettings = GetService<PaymentSettings>();
        paymentSettings.AllowRePostingPayments.Should().BeTrue("the default of nopCommerce");
        paymentSettings.AllowRePostingPayments = false;
        await settingService.SaveSettingAsync(paymentSettings);
        try
        {
            var order = await CreateOrderAsync();
            var payment = await CreatePaymentAsync(order);
            GoPayReports(payment, GoPayDefaults.PaymentState.CANCELED);

            ShouldOfferPayingAgain(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Cancelled), "PayAgain");
            (await GetService<IPaymentService>().CanRePostProcessPaymentAsync(order)).Should().BeFalse("nopCommerce's order page does not offer it");
        }
        finally
        {
            paymentSettings.AllowRePostingPayments = true;
            await settingService.SaveSettingAsync(paymentSettings);
        }
    }

    [Test]
    public async Task NoPageOffersPayingAgainWhileAnotherPaymentOfTheOrderIsWaitingForItsResult()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        await CreatePaymentAsync(order, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        GoPayReports(payment, GoPayDefaults.PaymentState.CANCELED);

        ShouldOfferPayingAgain(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Cancelled), null);
    }

    #endregion

    #region Plain words only

    [TestCase(GoPayDefaults.PaymentState.CANCELED, true)]
    [TestCase(GoPayDefaults.PaymentState.TIMEOUTED, false)]
    [TestCase("A_STATE_ADDED_LATER", false)]
    public async Task PageCarriesNothingGoPaySent(string state, bool chargeFailed)
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order, change: record =>
        {
            record.FailReason = "CARD_DECLINED_BY_ISSUER";
            record.PaymentInstrument = "PAYMENT_CARD";
            record.LastResponse = "{\"state\":\"CANCELED\",\"charge\":{\"fail_reason\":\"CARD_DECLINED_BY_ISSUER\"}}";
        });
        GoPayReports(payment, state, chargeFailed);

        var result = (ViewResult)await ReturnAsync(payment.GoPayPaymentId);

        var everything = JsonConvert.SerializeObject(new { result.Model, ViewData = result.ViewData.ToDictionary(item => item.Key, item => item.Value) });
        everything.Should().NotContain(state).And.NotContain("CARD_DECLINED").And.NotContain("PAYMENT_CARD")
            .And.NotContain(payment.GoPayPaymentId).And.NotContainEquivalentOf("gopay").And.NotContain(payment.GatewayUrl);
    }

    #endregion

    #region Never an error page

    [Test]
    public async Task FailureOfTheStatusCheckShowsTheVerifyingPageWithNothingAboutTheOrder()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .ThrowsAsync(new InvalidOperationException("the database is away"));

        IActionResult result = null;
        await FluentActions.Awaiting(async () => result = await ReturnAsync(payment.GoPayPaymentId)).Should().NotThrowAsync();

        ShouldSayNothingAboutTheOrder(ShouldBePage(result, PaymentResultPage.Verifying));
    }

    [Test]
    public async Task FailureOfThePageItselfLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.CREATED);
        Context.Mock<GoPayPublicModelFactory>()
            .Setup(factory => factory.PreparePaymentResultModelAsync(It.IsAny<PaymentResultPage>(), It.IsAny<Order>()))
            .ThrowsAsync(new InvalidOperationException("no texts"));

        IActionResult result = null;
        await FluentActions.Awaiting(async () => result = await ReturnAsync(payment.GoPayPaymentId)).Should().NotThrowAsync();

        ShouldBeHomePage(result);
    }

    [Test]
    public async Task StatusCheckThatGivesNeitherTheRecordNorTheOrderIsCompletedFromTheShop()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>()))
            .ReturnsAsync(new GoPaySyncResult { Outcome = GoPaySyncOutcome.NotChecked });

        ShouldShowOrder(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Verifying), order);
    }

    [Test]
    public async Task StatusCheckWithoutAResultLeadsToTheHomePage()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(payment.GoPayPaymentId, It.IsAny<string>())).ReturnsAsync((GoPaySyncResult)null);

        ShouldBeHomePage(await ReturnAsync(payment.GoPayPaymentId));
    }

    #endregion

    #region Filters of nopCommerce's public controllers

    [Test]
    public void ControllerIsAPublicControllerWithAntiforgeryValidation()
    {
        typeof(GoPayPublicController).Should().BeDerivedFrom<BasePublicController>();
        typeof(GoPayPublicController).GetCustomAttribute<AutoValidateAntiforgeryTokenAttribute>().Should().NotBeNull();
    }

    [Test]
    public void ReturnAddressIsNotRedirectedToAnAddressWithTheLanguage()
    {
        //the route of the return has no language part: the redirect of CheckLanguageSeoCode would lead to an address no route matches
        var action = typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.Return));

        action.GetCustomAttribute<CheckLanguageSeoCodeAttribute>().Should().NotBeNull();
        action.GetCustomAttribute<CheckLanguageSeoCodeAttribute>().IgnoreFilter.Should().BeTrue();
        GoPayDefaults.ReturnPath.Should().NotContain("{");
    }

    [Test]
    public void ReturnIsHandledInAClosedStore()
    {
        var action = typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.Return));

        action.GetCustomAttribute<CheckAccessClosedStoreAttribute>().Should().NotBeNull();
        action.GetCustomAttribute<CheckAccessClosedStoreAttribute>().IgnoreFilter.Should().BeTrue();
    }

    [Test]
    public void OtherActionsKeepTheFiltersOfNopCommerce()
    {
        foreach (var name in new[] { nameof(GoPayPublicController.PaymentFailed), nameof(GoPayPublicController.PayAgain) })
        {
            var action = typeof(GoPayPublicController).GetMethod(name);
            action.GetCustomAttribute<CheckLanguageSeoCodeAttribute>().Should().BeNull();
            action.GetCustomAttribute<CheckAccessClosedStoreAttribute>().Should().BeNull();
            action.GetCustomAttribute<CheckAccessPublicStoreAttribute>().Should().BeNull();
        }

        typeof(GoPayPublicController).GetMethod(nameof(GoPayPublicController.Return)).GetCustomAttribute<CheckAccessPublicStoreAttribute>().Should().BeNull();
    }

    [Test]
    public async Task PaidPaymentInAClosedStoreIsThankedOnThePluginsOwnPage()
    {
        //nopCommerce's "order completed" page would answer with the "store closed" page
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID);
        CloseStore();

        var result = await ReturnAsync(payment.GoPayPaymentId);

        ShouldSayNothingAboutTheOrder(ShouldBePage(result, PaymentResultPage.ThankYou));
        StatusChecks.Should().ContainSingle();
    }

    [Test]
    public async Task VisitorWhoMayEnterAClosedStoreGetsTheOrderCompletedPage()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAID);
        CloseStore(visitorMayEnter: true);

        ShouldBeOrderCompletedPage(await ReturnAsync(payment.GoPayPaymentId), order);
    }

    [Test]
    public async Task UnpaidPaymentInAClosedStoreStillGetsItsPage()
    {
        var order = await CreateOrderAsync();
        var payment = await CreatePaymentAsync(order);
        GoPayReports(payment, GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN);
        CloseStore();

        ShouldShowOrder(ShouldBePage(await ReturnAsync(payment.GoPayPaymentId), PaymentResultPage.Waiting), order);
    }

    #endregion
}

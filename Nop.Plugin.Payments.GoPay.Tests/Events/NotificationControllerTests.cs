using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Customers;
using Nop.Core.Http;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Controllers;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Customers;
using Nop.Services.Logging;
using Nop.Web.Framework;
using NUnit.Framework;
using IAuthenticationService = Nop.Services.Authentication.IAuthenticationService;

namespace Nop.Plugin.Payments.GoPay.Tests.Events;

/// <summary>
/// GoPay's notification: a call with a payment identifier that leads to the status check. GoPay is answered 200 when the check
/// is done or there is nothing to check, 503 when it could not be done; the call never creates a guest customer
/// </summary>
[TestFixture]
public class NotificationControllerTests : EventsTest
{
    private static readonly string _customerCookieName = $"{NopCookieDefaults.Prefix}{NopCookieDefaults.CustomerCookie}";

    private Mock<ILogger> _logger;
    private Mock<IWorkContext> _workContext;

    [SetUp]
    public void SetUp()
    {
        //the work context of the test container is shared by all tests: the current customer is not changed there
        _workContext = new Mock<IWorkContext>();
        Context.Use(_workContext.Object);

        _logger = new Mock<ILogger>();
        Context.Use(_logger.Object);
    }

    private static IRepository<GoPayExchange> Exchanges => GetService<IRepository<GoPayExchange>>();

    private static DefaultHttpContext NewHttpContext(string id = PAYMENT_ID)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Method = HttpMethods.Get;
        httpContext.Request.Protocol = "HTTP/1.1";
        httpContext.Request.Path = $"/{GoPayDefaults.NotificationPath}";
        httpContext.Request.QueryString = QueryString.Create("id", id ?? string.Empty);

        return httpContext;
    }

    private async Task<int> NotifyAsync(string id = PAYMENT_ID, DefaultHttpContext httpContext = null)
    {
        var controller = Context.Create<GoPayNotificationController>();
        controller.ControllerContext = new ControllerContext { HttpContext = httpContext ?? NewHttpContext(id) };

        var result = await controller.Notification(id);

        return result.Should().BeAssignableTo<StatusCodeResult>("GoPay gets a bare status: no page, no redirect").Which.StatusCode;
    }

    /// <summary>
    /// A work context as a call without any cookie has it: nobody is signed in, the address is not the one of the schedule tasks
    /// </summary>
    private WebWorkContext NewAnonymousWorkContext(HttpContext httpContext)
    {
        var httpContextAccessor = new Mock<IHttpContextAccessor>();
        httpContextAccessor.Setup(accessor => accessor.HttpContext).Returns(httpContext);

        return ActivatorUtilities.CreateInstance<WebWorkContext>(ServiceProvider, new Mock<IAuthenticationService>().Object, httpContextAccessor.Object);
    }

    [Test]
    public async Task KnownPaymentIsCheckedAndAnswered200()
    {
        var payment = await InsertPaymentAsync();
        await SaveSettingsAsync(NewSettings());

        (await NotifyAsync()).Should().Be(StatusCodes.Status200OK);

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));

        var exchange = await Exchanges.Table.SingleAsync();
        exchange.Direction.Should().Be(GoPayExchangeDirection.Notification);
        exchange.Method.Should().Be("GET");
        exchange.Path.Should().Be($"/Plugins/GoPay/Notification?id={PAYMENT_ID}");
        exchange.StatusCode.Should().Be(StatusCodes.Status200OK);
        exchange.GoPayPaymentId.Should().Be(PAYMENT_ID);
        exchange.OrderId.Should().Be(payment.OrderId);
        exchange.IsProduction.Should().BeFalse();
        exchange.GoId.Should().Be(GO_ID);
        exchange.Error.Should().BeNull();
        exchange.RequestContent.Should().BeNull("the content is kept only while the debug log is on");
    }

    [Test]
    public async Task TimeOfTheLastNotificationIsKeptOnTheAccountOfThePayment()
    {
        await InsertPaymentAsync(isProduction: true, goId: PRODUCTION_GO_ID);

        await NotifyAsync();

        (await GetAccountStateAsync(PRODUCTION_GO_ID, true)).LastNotificationOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        (await GetAccountStateAsync()).Should().BeNull("the account is the one the payment was created with");
    }

    [Test]
    public async Task UnknownPaymentIsAnswered200AndNothingChanges()
    {
        await InsertPaymentAsync();

        (await NotifyAsync("300000999")).Should().Be(StatusCodes.Status200OK);

        StatusChecks.Should().BeEmpty();
        (await Exchanges.Table.CountAsync()).Should().Be(0);
        (await GetAccountStateAsync()).Should().BeNull();
        _logger.VerifyNoOtherCalls();
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("' OR 1=1 --")]
    [TestCase("<script>alert(1)</script>")]
    public async Task MissingOrGarbageIdIsAnswered200(string id)
    {
        await InsertPaymentAsync();

        (await NotifyAsync(id)).Should().Be(StatusCodes.Status200OK);

        StatusChecks.Should().BeEmpty();
        (await Exchanges.Table.CountAsync()).Should().Be(0);
        _logger.VerifyNoOtherCalls();
    }

    [Test]
    public async Task IdLongerThanAnyPaymentIdentifierIsAnswered200WithoutLookingForIt()
    {
        Context.Use(new Mock<GoPayPaymentRecordService>(MockBehavior.Strict, GetService<IRepository<GoPayPayment>>()).Object);

        (await NotifyAsync(new string('9', 5000))).Should().Be(StatusCodes.Status200OK);

        StatusChecks.Should().BeEmpty();
        _workContext.VerifyNoOtherCalls();
    }

    [Test]
    public async Task IdIsTrimmed()
    {
        await InsertPaymentAsync();

        (await NotifyAsync($" {PAYMENT_ID} ")).Should().Be(StatusCodes.Status200OK);

        StatusChecks.Should().Equal((PAYMENT_ID, GoPayDefaults.SignalSource.NOTIFICATION));
    }

    [Test]
    public async Task GoPayThatCouldNotBeAskedIsAnswered503()
    {
        await InsertPaymentAsync();
        Outcomes[PAYMENT_ID] = GoPaySyncOutcome.NotChecked;

        (await NotifyAsync()).Should().Be(StatusCodes.Status503ServiceUnavailable);

        var exchange = await Exchanges.Table.SingleAsync();
        exchange.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
        exchange.Error.Should().NotBeNullOrEmpty();
        (await GetAccountStateAsync()).LastNotificationOnUtc.Should().NotBeNull("the notification arrived, whatever came of it");
    }

    [TestCase(GoPaySyncFailure.CredentialsMissing)]
    [TestCase(GoPaySyncFailure.PaymentNotFound)]
    public async Task CheckThatRepeatingCannotCureIsAnswered200(GoPaySyncFailure failure)
    {
        //GoPay does not know the payment, or its credentials are gone: another call would end the same way
        await InsertPaymentAsync();
        CannotBeChecked(PAYMENT_ID, failure);

        (await NotifyAsync()).Should().Be(StatusCodes.Status200OK);

        (await Exchanges.Table.SingleAsync()).StatusCode.Should().Be(StatusCodes.Status200OK);
    }

    [TestCase(GoPaySyncFailure.CredentialsRejected)]
    [TestCase(GoPaySyncFailure.NoAnswer)]
    [TestCase(GoPaySyncFailure.GoPayError)]
    [TestCase(GoPaySyncFailure.EffectInProgress)]
    [TestCase(GoPaySyncFailure.Error)]
    public async Task CheckThatWasNotMadeIsAnswered503WhateverTheReason(GoPaySyncFailure failure)
    {
        //among them: GoPay reports the payment as paid and another request holds the right to mark the order as paid
        await InsertPaymentAsync();
        CannotBeChecked(PAYMENT_ID, failure);

        (await NotifyAsync()).Should().Be(StatusCodes.Status503ServiceUnavailable);

        (await Exchanges.Table.SingleAsync()).StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
    }

    [Test]
    public void EveryReasonOfACheckThatWasNotMadeIsCoveredAbove()
    {
        //a reason added later has to be put where it belongs: here, or among the refusals below
        Enum.GetValues<GoPaySyncFailure>().Should().BeEquivalentTo(new[]
        {
            GoPaySyncFailure.None,
            GoPaySyncFailure.CredentialsMissing, GoPaySyncFailure.CredentialsRejected, GoPaySyncFailure.NoAnswer, GoPaySyncFailure.GoPayError,
            GoPaySyncFailure.PaymentNotFound, GoPaySyncFailure.EffectInProgress, GoPaySyncFailure.Error,
            GoPaySyncFailure.PaymentMismatch, GoPaySyncFailure.ForeignPaymentMethod, GoPaySyncFailure.OrderNotFound
        });
    }

    [TestCase(GoPaySyncFailure.PaymentMismatch)]
    [TestCase(GoPaySyncFailure.ForeignPaymentMethod)]
    [TestCase(GoPaySyncFailure.OrderNotFound)]
    public async Task RefusalToActIsAnswered200(GoPaySyncFailure failure)
    {
        await InsertPaymentAsync();
        Outcomes[PAYMENT_ID] = GoPaySyncOutcome.Refused;
        Failures[PAYMENT_ID] = failure;

        (await NotifyAsync()).Should().Be(StatusCodes.Status200OK);
    }

    [TestCase(GoPaySyncOutcome.Synchronized)]
    [TestCase(GoPaySyncOutcome.Refused)]
    [TestCase(GoPaySyncOutcome.UnknownPayment)]
    public async Task CompletedCheckIsAnswered200(GoPaySyncOutcome outcome)
    {
        await InsertPaymentAsync();
        Outcomes[PAYMENT_ID] = outcome;

        (await NotifyAsync()).Should().Be(StatusCodes.Status200OK);
    }

    [Test]
    public async Task FailureIsAnswered503AndWrittenToTheSystemLog()
    {
        await InsertPaymentAsync();
        var failure = new InvalidOperationException("the database is gone");
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(It.IsAny<string>(), It.IsAny<string>())).ThrowsAsync(failure);

        (await NotifyAsync()).Should().Be(StatusCodes.Status503ServiceUnavailable);

        _logger.Verify(logger => logger.ErrorAsync(It.Is<string>(message => message.StartsWith($"{GoPayDefaults.LogPrefix}: ")), failure, null), Times.Once);
        var exchange = await Exchanges.Table.SingleAsync();
        exchange.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);
        exchange.Error.Should().Be("the database is gone");
    }

    [Test]
    public async Task FailureBeforeThePaymentIsFoundIsAnswered503()
    {
        _workContext.Setup(workContext => workContext.SetCurrentCustomerAsync(It.IsAny<Customer>())).ThrowsAsync(new InvalidOperationException("no database"));

        (await NotifyAsync()).Should().Be(StatusCodes.Status503ServiceUnavailable);

        StatusChecks.Should().BeEmpty();
    }

    [Test]
    public async Task CallIsKeptWithoutTheCookiesWhileTheDebugLogIsOn()
    {
        await InsertPaymentAsync();
        await SaveSettingsAsync(NewSettings(debugLog: true));
        var httpContext = NewHttpContext();
        httpContext.Request.Headers.UserAgent = "GoPay notifier";
        httpContext.Request.Headers.Cookie = ".Nop.Authentication=very-secret-ticket";

        await NotifyAsync(httpContext: httpContext);

        var content = (await Exchanges.Table.SingleAsync()).RequestContent;
        content.Should().StartWith($"GET /Plugins/GoPay/Notification?id={PAYMENT_ID} HTTP/1.1");
        content.Should().Contain("User-Agent: GoPay notifier");
        content.Should().NotContain("very-secret-ticket");
    }

    [Test]
    public async Task BackgroundTaskCustomerIsSetBeforeAnythingAsksForTheCurrentCustomer()
    {
        await InsertPaymentAsync();
        var customerSetBeforeTheCheck = false;
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(() =>
            {
                customerSetBeforeTheCheck = _workContext.Invocations.Any(invocation => invocation.Method.Name == nameof(IWorkContext.SetCurrentCustomerAsync));

                return Task.FromResult(new GoPaySyncResult { Outcome = GoPaySyncOutcome.Synchronized });
            });

        await NotifyAsync();

        customerSetBeforeTheCheck.Should().BeTrue();
        _workContext.Verify(workContext => workContext.SetCurrentCustomerAsync(
            It.Is<Customer>(customer => customer.SystemName == NopCustomerDefaults.BackgroundTaskCustomerName)), Times.Once);
    }

    [Test]
    public async Task NoGuestCustomerIsCreatedAndTheCallerGetsNoCustomerCookie()
    {
        await InsertPaymentAsync();
        var customers = GetService<IRepository<Customer>>();
        var backgroundTaskCustomer = await GetService<ICustomerService>().GetOrCreateBackgroundTaskUserAsync();

        //the real work context, as a call from GoPay's server meets it
        var httpContext = NewHttpContext();
        var workContext = NewAnonymousWorkContext(httpContext);
        Context.Use<IWorkContext>(workContext);

        //what marking an order as paid does somewhere inside nopCommerce: it asks who the current customer is
        Customer currentCustomer = null;
        Synchronizer.Setup(synchronizer => synchronizer.SynchronizeAsync(It.IsAny<string>(), It.IsAny<string>()))
            .Returns(async () =>
            {
                currentCustomer = await workContext.GetCurrentCustomerAsync();

                return new GoPaySyncResult { Outcome = GoPaySyncOutcome.Synchronized };
            });
        var customerCount = await customers.Table.CountAsync();

        (await NotifyAsync(httpContext: httpContext)).Should().Be(StatusCodes.Status200OK);

        currentCustomer.Id.Should().Be(backgroundTaskCustomer.Id);
        (await customers.Table.CountAsync()).Should().Be(customerCount);
        httpContext.Response.Headers.SetCookie.ToArray().Should().NotContain(cookie => cookie.StartsWith(_customerCookieName),
            "a browser that opens the address must not become the built-in customer");

        //the same call without the precaution does insert a guest and hands out the cookie: the checks above would notice
        var unprotectedHttpContext = NewHttpContext();
        var guest = await NewAnonymousWorkContext(unprotectedHttpContext).GetCurrentCustomerAsync();
        try
        {
            guest.Id.Should().NotBe(backgroundTaskCustomer.Id);
            (await customers.Table.CountAsync()).Should().Be(customerCount + 1);
            unprotectedHttpContext.Response.Headers.SetCookie.ToArray().Should().Contain(cookie => cookie.StartsWith(_customerCookieName));
        }
        finally
        {
            await GetService<IRepository<CustomerCustomerRoleMapping>>().DeleteAsync(mapping => mapping.CustomerId == guest.Id);
            await customers.DeleteAsync(customer => customer.Id == guest.Id);
        }
    }
}

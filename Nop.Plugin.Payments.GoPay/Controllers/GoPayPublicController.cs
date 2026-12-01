using Microsoft.AspNetCore.Mvc;
using Nop.Core;
using Nop.Core.Domain;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Core.Http;
using Nop.Plugin.Payments.GoPay.Factories;
using Nop.Plugin.Payments.GoPay.Models.Public;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Security;
using Nop.Web.Controllers;
using Nop.Web.Framework.Mvc.Filters;

namespace Nop.Plugin.Payments.GoPay.Controllers;

/// <summary>
/// Represents the controller of the pages the customer sees: the return from the gateway, its result pages and paying again.
/// No action shows an error page: whatever goes wrong ends on a page of the plugin or of nopCommerce
/// </summary>
[AutoValidateAntiforgeryToken]
public class GoPayPublicController : BasePublicController
{
    #region Fields

    private readonly GoPayPayAgainService _payAgainService;
    private readonly GoPayPaymentRecordService _paymentRecordService;
    private readonly GoPayPaymentService _paymentService;
    private readonly GoPayPublicModelFactory _publicModelFactory;
    private readonly GoPaySynchronizer _synchronizer;
    private readonly ILogger _logger;
    private readonly IOrderService _orderService;
    private readonly IPermissionService _permissionService;
    private readonly IStoreContext _storeContext;
    private readonly IWorkContext _workContext;
    private readonly StoreInformationSettings _storeInformationSettings;

    private const string RESULT_VIEW = "~/Plugins/Payments.GoPay/Views/Public/PaymentResult.cshtml";

    #endregion

    #region Ctor

    public GoPayPublicController(GoPayPayAgainService payAgainService,
        GoPayPaymentRecordService paymentRecordService,
        GoPayPaymentService paymentService,
        GoPayPublicModelFactory publicModelFactory,
        GoPaySynchronizer synchronizer,
        ILogger logger,
        IOrderService orderService,
        IPermissionService permissionService,
        IStoreContext storeContext,
        IWorkContext workContext,
        StoreInformationSettings storeInformationSettings)
    {
        _payAgainService = payAgainService;
        _paymentRecordService = paymentRecordService;
        _paymentService = paymentService;
        _publicModelFactory = publicModelFactory;
        _synchronizer = synchronizer;
        _logger = logger;
        _orderService = orderService;
        _permissionService = permissionService;
        _storeContext = storeContext;
        _workContext = workContext;
        _storeInformationSettings = storeInformationSettings;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Show a result page
    /// </summary>
    /// <param name="page">Page</param>
    /// <param name="order">Order; null for a page that says nothing about the order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    private async Task<IActionResult> PageAsync(PaymentResultPage page, Order order = null)
    {
        return View(RESULT_VIEW, await _publicModelFactory.PreparePaymentResultModelAsync(page, order));
    }

    /// <summary>
    /// Send the visitor to the home page
    /// </summary>
    /// <returns>Action result</returns>
    private IActionResult Home()
    {
        return RedirectToRoute(NopRouteNames.General.HOMEPAGE);
    }

    /// <summary>
    /// Show nopCommerce's own "order completed" page of a paid order
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    private async Task<IActionResult> OrderCompletedAsync(Order order)
    {
        //nopCommerce does not show its pages while the store is closed; the customer who has just paid is thanked nevertheless
        if (_storeInformationSettings.StoreClosed && !await _permissionService.AuthorizeAsync(StandardPermission.PublicStore.ACCESS_CLOSED_STORE))
            return await PageAsync(PaymentResultPage.ThankYou);

        return RedirectToRoute(NopRouteNames.Standard.CHECKOUT_COMPLETED, new { orderId = order.Id });
    }

    /// <summary>
    /// Get a value indicating whether the visitor is the customer of an order and is in the store the order was placed in
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains true when the visitor may see and pay the order
    /// </returns>
    private async Task<bool> IsOrderOfVisitorAsync(Order order)
    {
        var customer = await _workContext.GetCurrentCustomerAsync();
        var store = await _storeContext.GetCurrentStoreAsync();

        return customer is not null && store is not null && order.CustomerId == customer.Id && order.StoreId == store.Id;
    }

    /// <summary>
    /// Get an order the visitor may see and pay through the plugin
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the order; null when there is no such order, it is deleted, it belongs to another customer,
    /// to another store or to another payment method
    /// </returns>
    private async Task<Order> GetOrderOfVisitorAsync(int orderId)
    {
        var order = await _orderService.GetOrderByIdAsync(orderId);
        if (order is null || order.Deleted || !await IsOrderOfVisitorAsync(order))
            return null;

        return GoPayDefaults.SystemName.Equals(order.PaymentMethodSystemName, StringComparison.OrdinalIgnoreCase) ? order : null;
    }

    /// <summary>
    /// Get a value indicating whether a status check found the payment paid
    /// </summary>
    /// <param name="result">Result of the status check</param>
    /// <returns>True when GoPay reports the payment as paid</returns>
    private static bool IsReportedPaid(GoPaySyncResult result)
    {
        return result?.Outcome == GoPaySyncOutcome.Synchronized &&
            GoPayDefaults.PaymentState.PAID.Equals(result.State, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Get the page for the state GoPay reports for a payment of an unpaid order
    /// </summary>
    /// <param name="result">Result of the status check</param>
    /// <returns>Page</returns>
    private static PaymentResultPage GetPageOfState(GoPaySyncResult result)
    {
        //GoPay could not be asked, the plugin refused to act on its answer, or the payment is paid and another request
        //that is marking the order as paid was not seen to finish
        if (result.Outcome != GoPaySyncOutcome.Synchronized)
            return PaymentResultPage.Verifying;

        return result.State?.ToUpperInvariant() switch
        {
            GoPayDefaults.PaymentState.PAYMENT_METHOD_CHOSEN => PaymentResultPage.Waiting,
            GoPayDefaults.PaymentState.CREATED => PaymentResultPage.NotCompleted,
            GoPayDefaults.PaymentState.CANCELED => result.ChargeFailed ? PaymentResultPage.Failed : PaymentResultPage.Cancelled,
            GoPayDefaults.PaymentState.TIMEOUTED => PaymentResultPage.TimedOut,
            //a state the plugin does not expect here
            _ => PaymentResultPage.Verifying
        };
    }

    /// <summary>
    /// Write an error to the system log; a failure to write it is ignored
    /// </summary>
    /// <param name="message">Message</param>
    /// <param name="exception">Exception</param>
    /// <returns>A task that represents the asynchronous operation</returns>
    private async Task LogErrorAsync(string message, Exception exception)
    {
        try
        {
            await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix}: {message} {exception.Message}", exception);
        }
        catch
        {
            //ignored
        }
    }

    /// <summary>
    /// The return from the gateway
    /// </summary>
    /// <param name="id">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    private async Task<IActionResult> ReturnAsync(string id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return Home();

        //the return says nothing about the payment; GoPay is asked (RET-1)
        var result = await _synchronizer.SynchronizeAsync(id.Trim(), GoPayDefaults.SignalSource.RETURN);

        //a payment the shop does not know
        if (result is null || result.Outcome == GoPaySyncOutcome.UnknownPayment)
            return Home();

        var payment = result.Payment ?? await _paymentRecordService.GetByGoPayPaymentIdAsync(id.Trim());
        var order = result.Order ?? (payment is null ? null : await _orderService.GetOrderByIdAsync(payment.OrderId));
        if (order is null)
            return Home();

        //somebody else than the order's customer, or the same customer in another browser or another store:
        //the status check has been done, the page says nothing about the order (RET-2, MS-2)
        if (!await IsOrderOfVisitorAsync(order))
            return await PageAsync(PaymentResultPage.ThankYou);

        if (order.Deleted)
            return Home();

        //the order was cancelled in the meantime (RET-5)
        if (order.OrderStatus == OrderStatus.Cancelled)
            return await PageAsync(IsReportedPaid(result) ? PaymentResultPage.OrderCancelledPaid : PaymentResultPage.OrderCancelled, order);

        if (IsReportedPaid(result) || order.PaymentStatus == PaymentStatus.Paid)
            return await OrderCompletedAsync(order);

        return await PageAsync(GetPageOfState(result), order);
    }

    /// <summary>
    /// The page of an order whose payment could not be created
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    private async Task<IActionResult> PaymentFailedAsync(int orderId)
    {
        var order = await GetOrderOfVisitorAsync(orderId);
        if (order is null)
            return Home();

        //the address can be opened again later, when the page is no longer true
        if (order.OrderStatus == OrderStatus.Cancelled)
            return await PageAsync(PaymentResultPage.OrderCancelled, order);

        if (order.PaymentStatus == PaymentStatus.Paid)
            return await OrderCompletedAsync(order);

        if (await _payAgainService.HasPaymentUnderWayAsync(order))
            return await PageAsync(PaymentResultPage.Waiting, order);

        //a payment was paid and the order is not marked yet: nothing failed and nothing is to be paid again
        if (await _payAgainService.HasPaidPaymentAsync(order))
            return await PageAsync(PaymentResultPage.Verifying, order);

        return await PageAsync(PaymentResultPage.Failed, order);
    }

    /// <summary>
    /// Paying an order again
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    private async Task<IActionResult> PayAgainAsync(int orderId)
    {
        var order = await GetOrderOfVisitorAsync(orderId);
        if (order is null)
            return Home();

        if (order.OrderStatus == OrderStatus.Cancelled)
            return await PageAsync(PaymentResultPage.OrderCancelled, order);

        if (order.PaymentStatus == PaymentStatus.Paid)
            return await OrderCompletedAsync(order);

        //what the shop has stored may be out of date: GoPay is asked about the newest payment of the order
        //and about every older one that can still become paid
        var results = new List<GoPaySyncResult>();
        var payments = await _paymentRecordService.GetByOrderIdAsync(order.Id);
        foreach (var payment in payments.Where((payment, index) => index == 0 || !GoPayDefaults.PaymentState.Closed.Contains(payment.State, StringComparer.OrdinalIgnoreCase)))
        {
            var result = await _synchronizer.SynchronizeAsync(payment.GoPayPaymentId, GoPayDefaults.SignalSource.PAY_AGAIN);
            if (result is null)
                continue;

            results.Add(result);
            if (result.Order?.Id == order.Id)
                order = result.Order;
        }

        if (order.OrderStatus == OrderStatus.Cancelled)
            return await PageAsync(results.Any(IsReportedPaid) ? PaymentResultPage.OrderCancelledPaid : PaymentResultPage.OrderCancelled, order);

        if (results.Any(IsReportedPaid) || order.PaymentStatus == PaymentStatus.Paid)
            return await OrderCompletedAsync(order);

        //a payment is waiting for its result: a second one could charge the customer twice (PAY-6)
        if (await _payAgainService.HasPaymentUnderWayAsync(order))
            return await PageAsync(PaymentResultPage.Waiting, order);

        //GoPay reports a payment as paid and the order is not marked yet: another request is marking it and was not seen
        //to finish, or marking it failed and the next signal repeats it. Nothing more is charged meanwhile
        if (results.Any(result => result.Failure == GoPaySyncFailure.EffectInProgress) || await _payAgainService.HasPaidPaymentAsync(order))
            return await PageAsync(PaymentResultPage.Verifying, order);

        //nothing to pay, for example a refunded order; nopCommerce's order page says what the order is like
        if (!await _payAgainService.CanPayAsync(order))
            return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId = order.Id });

        //GoPay reports something else than the shop created; the merchant has been alerted and nothing more is charged meanwhile
        if (results.Any(result => result.Outcome == GoPaySyncOutcome.Refused))
            return await PageAsync(PaymentResultPage.Verifying, order);

        //the customer continues with the payment nobody tried to pay yet
        var reusablePayment = await _payAgainService.FindReusablePaymentAsync(order);
        if (reusablePayment is not null)
            return Redirect(reusablePayment.GatewayUrl);

        //or gets a new one
        var start = await _paymentService.StartAsync(order);
        if (start is { Success: true } && !string.IsNullOrEmpty(start.RedirectUrl))
            return Redirect(start.RedirectUrl);

        return RedirectToRoute(GoPayDefaults.Route.PaymentFailed, new { orderId = order.Id });
    }

    #endregion

    #region Methods

    /// <summary>
    /// The customer's browser comes back from the gateway. The return proves nothing; it leads to the status check
    /// and then to the page for the state GoPay reports.
    /// The address has no language part, so the redirect to the address with the language is switched off: it would lead
    /// to an address no route matches. The return is handled in a closed store too: the status check must run
    /// and the customer who paid gets an answer
    /// </summary>
    /// <param name="id">GoPay payment identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    [CheckLanguageSeoCode(ignore: true)]
    [CheckAccessClosedStore(ignore: true)]
    public async Task<IActionResult> Return(string id)
    {
        try
        {
            return await ReturnAsync(id);
        }
        catch (Exception exception)
        {
            //the identifier is whatever the address carried
            await LogErrorAsync($"The return from the gateway for the payment '{(id?.Length > 32 ? id[..32] : id)}' could not be handled.", exception);
        }

        try
        {
            //nothing is known for sure, so nothing about the order is said
            return await PageAsync(PaymentResultPage.Verifying);
        }
        catch
        {
            return Home();
        }
    }

    /// <summary>
    /// The "payment failed" page of an order whose payment could not be created
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    public async Task<IActionResult> PaymentFailed(int orderId)
    {
        try
        {
            return await PaymentFailedAsync(orderId);
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"The \"payment failed\" page of the order with the identifier {orderId} could not be shown.", exception);
        }

        //nopCommerce's order page checks on its own whose order it is
        return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId });
    }

    /// <summary>
    /// The customer wants to pay an unpaid order again
    /// </summary>
    /// <param name="orderId">Order identifier</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the action result
    /// </returns>
    [HttpPost]
    public async Task<IActionResult> PayAgain(int orderId)
    {
        try
        {
            return await PayAgainAsync(orderId);
        }
        catch (Exception exception)
        {
            await LogErrorAsync($"Paying the order with the identifier {orderId} again could not be started.", exception);
        }

        //nopCommerce's order page checks on its own whose order it is
        return RedirectToRoute(NopRouteNames.Standard.ORDER_DETAILS, new { orderId });
    }

    #endregion
}

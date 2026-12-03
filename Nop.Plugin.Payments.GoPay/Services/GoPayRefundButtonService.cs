using Nop.Core;
using Nop.Core.Domain.Orders;
using Nop.Services.Logging;
using Nop.Services.Orders;
using Nop.Services.Payments;

namespace Nop.Plugin.Payments.GoPay.Services;

/// <summary>
/// Represents the service behind nopCommerce's "Refund" and "Partial refund" buttons for an order paid with GoPay;
/// it stands in for <see cref="IOrderProcessingService.RefundAsync"/> and <see cref="IOrderProcessingService.PartiallyRefundAsync"/>
/// (see Infrastructure/GoPayOrderProcessingProxy). GoPay only accepts a refund request and settles it later, while nopCommerce
/// changes the order, publishes its event and sends its e-mails as soon as a refund is answered without an error.
/// Here an accepted request leaves the order as it is and is told to the merchant as a success; the status check records
/// the refund on the order when GoPay confirms it. A request that was not accepted is an error, as nopCommerce has it
/// </summary>
public class GoPayRefundButtonService
{
    #region Fields

    private readonly GoPayRefundNoticeService _noticeService;
    private readonly GoPayRefundService _refundService;
    private readonly ILogger _logger;
    private readonly IOrderService _orderService;

    #endregion

    #region Ctor

    public GoPayRefundButtonService(GoPayRefundNoticeService noticeService,
        GoPayRefundService refundService,
        ILogger logger,
        IOrderService orderService)
    {
        _noticeService = noticeService;
        _refundService = refundService;
        _logger = logger;
        _orderService = orderService;
    }

    #endregion

    #region Utilities

    /// <summary>
    /// Ask GoPay for a refund and tell the merchant how it ended
    /// </summary>
    /// <param name="order">Order</param>
    /// <param name="amountToRefund">Amount to refund</param>
    /// <param name="isPartialRefund">Whether it is a partial refund</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the errors; empty when GoPay accepted the request
    /// </returns>
    private async Task<IList<string>> RequestAsync(Order order, decimal amountToRefund, bool isPartialRefund)
    {
        var result = await _refundService.RequestRefundAsync(new RefundPaymentRequest
        {
            Order = order,
            AmountToRefund = amountToRefund,
            IsPartialRefund = isPartialRefund
        });

        if (result.Accepted)
        {
            _noticeService.Add(order.Id, result.Message);

            return new List<string>();
        }

        //what nopCommerce does with an error of a payment method: a note and an entry in the system log
        var note = isPartialRefund ? "Unable to partially refund order" : "Unable to refund order";
        await _orderService.InsertOrderNoteAsync(new OrderNote
        {
            OrderId = order.Id,
            Note = $"{note}. Error 0: {result.Message}",
            DisplayToCustomer = false,
            CreatedOnUtc = DateTime.UtcNow
        });
        await _logger.ErrorAsync($"{GoPayDefaults.LogPrefix} {note} {order.Id}. {result.Message}");

        return new List<string> { result.Message };
    }

    #endregion

    #region Methods

    /// <summary>
    /// Refund an order paid with GoPay in full, for nopCommerce's "Refund" button. The checks are nopCommerce's
    /// </summary>
    /// <param name="orderProcessingService">nopCommerce's order processing service, for its checks</param>
    /// <param name="order">Order</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the errors; empty when GoPay accepted the request
    /// </returns>
    /// <exception cref="NopException">nopCommerce does not allow a refund of the order</exception>
    public virtual async Task<IList<string>> RefundAsync(IOrderProcessingService orderProcessingService, Order order)
    {
        ArgumentNullException.ThrowIfNull(orderProcessingService);
        ArgumentNullException.ThrowIfNull(order);

        if (!await orderProcessingService.CanRefundAsync(order))
            throw new NopException("Cannot do refund for order.");

        return await RequestAsync(order, order.OrderTotal, false);
    }

    /// <summary>
    /// Refund a part of an order paid with GoPay, for nopCommerce's "Partial refund" button. The checks are nopCommerce's
    /// </summary>
    /// <param name="orderProcessingService">nopCommerce's order processing service, for its checks</param>
    /// <param name="order">Order</param>
    /// <param name="amountToRefund">Amount to refund, in the primary store currency</param>
    /// <returns>
    /// A task that represents the asynchronous operation
    /// The task result contains the errors; empty when GoPay accepted the request
    /// </returns>
    /// <exception cref="NopException">nopCommerce does not allow a refund of the amount</exception>
    public virtual async Task<IList<string>> PartiallyRefundAsync(IOrderProcessingService orderProcessingService, Order order, decimal amountToRefund)
    {
        ArgumentNullException.ThrowIfNull(orderProcessingService);
        ArgumentNullException.ThrowIfNull(order);

        if (!await orderProcessingService.CanPartiallyRefundAsync(order, amountToRefund))
            throw new NopException("Cannot do partial refund for order.");

        return await RequestAsync(order, amountToRefund, true);
    }

    #endregion
}

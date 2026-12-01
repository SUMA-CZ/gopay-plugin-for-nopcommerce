using Nop.Core.Domain.Orders;
using Nop.Services.Events;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Counts the order events nopCommerce publishes. The nopCommerce test container registers every event consumer it finds,
/// this one included; <see cref="GoPayTest"/> resets it before each test
/// </summary>
public class EventRecorder : IConsumer<OrderPaidEvent>, IConsumer<OrderStatusChangedEvent>, IConsumer<OrderRefundedEvent>
{
    /// <summary>
    /// Gets the identifiers of the orders an "order paid" event was published for, one entry per event
    /// </summary>
    public static List<int> PaidOrderIds { get; } = new();

    /// <summary>
    /// Gets the status changes published, one entry per event
    /// </summary>
    public static List<(int OrderId, OrderStatus Previous, OrderStatus Current)> StatusChanges { get; } = new();

    /// <summary>
    /// Gets the refunds published, one entry per event
    /// </summary>
    public static List<(int OrderId, decimal Amount)> Refunds { get; } = new();

    public static void Reset()
    {
        lock (PaidOrderIds)
        {
            PaidOrderIds.Clear();
            StatusChanges.Clear();
            Refunds.Clear();
        }
    }

    public Task HandleEventAsync(OrderPaidEvent eventMessage)
    {
        lock (PaidOrderIds)
            PaidOrderIds.Add(eventMessage.Order.Id);

        return Task.CompletedTask;
    }

    public Task HandleEventAsync(OrderStatusChangedEvent eventMessage)
    {
        lock (PaidOrderIds)
            StatusChanges.Add((eventMessage.Order.Id, eventMessage.PreviousOrderStatus, eventMessage.Order.OrderStatus));

        return Task.CompletedTask;
    }

    public Task HandleEventAsync(OrderRefundedEvent eventMessage)
    {
        lock (PaidOrderIds)
            Refunds.Add((eventMessage.Order.Id, eventMessage.Amount));

        return Task.CompletedTask;
    }
}

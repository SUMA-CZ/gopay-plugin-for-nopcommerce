using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Infrastructure;

/// <summary>
/// Stands in front of the order processing service the shop has registered (nopCommerce's own, or one that another plugin
/// registered before this one). <see cref="IOrderProcessingService.RefundAsync"/> and <see cref="IOrderProcessingService.PartiallyRefundAsync"/>
/// of an order paid with GoPay go to <see cref="GoPayRefundButtonService"/>; every other call, and every call for another
/// payment method, goes to the registered service unchanged.
/// A proxy and not a class that implements the interface: it passes on what it does not handle without naming it, so it
/// keeps working when nopCommerce adds a member, and the plugin assembly refers to no operation it never calls itself
/// (see NeverCancelsTests)
/// </summary>
public class GoPayOrderProcessingProxy : DispatchProxy
{
    #region Fields

    private static readonly MethodInfo _refundMethod =
        typeof(IOrderProcessingService).GetMethod(nameof(IOrderProcessingService.RefundAsync), [typeof(Order)]);

    private static readonly MethodInfo _partiallyRefundMethod =
        typeof(IOrderProcessingService).GetMethod(nameof(IOrderProcessingService.PartiallyRefundAsync), [typeof(Order), typeof(decimal)]);

    private IOrderProcessingService _registered;
    private IServiceProvider _serviceProvider;

    #endregion

    #region Utilities

    /// <summary>
    /// Get a value indicating whether an order was placed with GoPay
    /// </summary>
    /// <param name="order">Order</param>
    /// <returns>True when it was</returns>
    private static bool IsGoPayOrder(object order)
    {
        return order is Order { PaymentMethodSystemName: var systemName } &&
            string.Equals(systemName, GoPayDefaults.SystemName, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Build the service a registration describes
    /// </summary>
    /// <param name="descriptor">Registration</param>
    /// <param name="serviceProvider">Container</param>
    /// <returns>Service</returns>
    private static IOrderProcessingService CreateRegistered(ServiceDescriptor descriptor, IServiceProvider serviceProvider)
    {
        return (IOrderProcessingService)(descriptor.ImplementationInstance
            ?? descriptor.ImplementationFactory?.Invoke(serviceProvider)
            ?? ActivatorUtilities.CreateInstance(serviceProvider, descriptor.ImplementationType));
    }

    #endregion

    #region Methods

    /// <summary>
    /// Create a proxy in front of a service
    /// </summary>
    /// <param name="registered">Service the shop has registered</param>
    /// <param name="serviceProvider">Container of the request, to take <see cref="GoPayRefundButtonService"/> from when it is needed</param>
    /// <returns>Proxy</returns>
    public static IOrderProcessingService Create(IOrderProcessingService registered, IServiceProvider serviceProvider)
    {
        ArgumentNullException.ThrowIfNull(registered);
        ArgumentNullException.ThrowIfNull(serviceProvider);

        var proxy = Create<IOrderProcessingService, GoPayOrderProcessingProxy>();
        var self = (GoPayOrderProcessingProxy)(object)proxy;
        self._registered = registered;
        self._serviceProvider = serviceProvider;

        return proxy;
    }

    /// <summary>
    /// Put a proxy in front of the order processing service registered so far. A plugin that registers the service after
    /// this one (its NopStartup has a higher Order) replaces the proxy; then the payment method answers nopCommerce's refund
    /// with an error, so that the order is not changed before GoPay confirms the refund
    /// </summary>
    /// <param name="services">Collection of service descriptors</param>
    public static void Register(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var registered = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(IOrderProcessingService) && !descriptor.IsKeyedService);
        if (registered is null)
            return;

        services.Remove(registered);
        services.Add(new ServiceDescriptor(typeof(IOrderProcessingService),
            serviceProvider => Create(CreateRegistered(registered, serviceProvider), serviceProvider), registered.Lifetime));
    }

    /// <summary>
    /// Handle a call of the interface
    /// </summary>
    /// <param name="targetMethod">Called method</param>
    /// <param name="args">Arguments</param>
    /// <returns>Result</returns>
    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        if (targetMethod == _refundMethod && IsGoPayOrder(args[0]))
            return _serviceProvider.GetRequiredService<GoPayRefundButtonService>().RefundAsync(_registered, (Order)args[0]);

        if (targetMethod == _partiallyRefundMethod && IsGoPayOrder(args[0]))
            return _serviceProvider.GetRequiredService<GoPayRefundButtonService>().PartiallyRefundAsync(_registered, (Order)args[0], (decimal)args[1]);

        return targetMethod.Invoke(_registered, BindingFlags.DoNotWrapExceptions, null, args, null);
    }

    #endregion
}

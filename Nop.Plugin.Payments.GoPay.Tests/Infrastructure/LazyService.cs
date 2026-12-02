using System.Reflection;
using Microsoft.Extensions.DependencyInjection;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Stands for a service of nopCommerce and builds it when it is called for the first time
/// </summary>
public class LazyService : DispatchProxy
{
    private Lazy<object> _service;

    /// <summary>
    /// Create a stand-in for a service
    /// </summary>
    /// <param name="type">Interface of the service</param>
    /// <param name="serviceProvider">Container the service is taken from</param>
    public static object Create(Type type, IServiceProvider serviceProvider)
    {
        var proxy = Create(type, typeof(LazyService));
        ((LazyService)proxy)._service = new Lazy<object>(() => serviceProvider.GetRequiredService(type));

        return proxy;
    }

    protected override object Invoke(MethodInfo targetMethod, object[] args)
    {
        return targetMethod.Invoke(_service.Value, BindingFlags.DoNotWrapExceptions, null, args, null);
    }
}

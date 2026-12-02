using Microsoft.Extensions.DependencyInjection;
using Moq;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Services.Api;
using Nop.Services.Orders;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// Builds the classes of the plugin for a test. A class of the plugin is constructed from its constructor,
/// whose parameters are resolved the same way; everything else comes from the nopCommerce test container.
/// Each instance is created once per context, so services share their dependencies as in one request.
/// Replace anything with <see cref="Use{T}"/> or <see cref="Mock{T}"/> before the first <see cref="Get{T}"/> that needs it
/// </summary>
public class GoPayTestContext : IServiceProvider
{
    private readonly IServiceProvider _serviceProvider;
    private readonly Dictionary<Type, object> _instances = new();
    private readonly Dictionary<Type, Type> _substitutes = new();

    public GoPayTestContext(IServiceProvider serviceProvider)
    {
        _serviceProvider = serviceProvider;
    }

    /// <summary>
    /// Gets the handler behind the HttpClient of the GoPay client: queue the answers of GoPay here, read the sent requests from it
    /// </summary>
    public StubHttpMessageHandler Http { get; } = new();

    /// <summary>
    /// Get an instance: the replacement given by Use or Mock, a class of the plugin built by hand, or a service of nopCommerce
    /// </summary>
    public T Get<T>()
    {
        return (T)Get(typeof(T));
    }

    /// <summary>
    /// Get an instance by type, for a class of the plugin that takes its services from the container itself
    /// </summary>
    public object GetService(Type serviceType)
    {
        return Get(serviceType);
    }

    /// <summary>
    /// Get an instance by type
    /// </summary>
    public object Get(Type type)
    {
        if (_instances.TryGetValue(type, out var instance))
            return instance;

        if (type == typeof(IServiceProvider))
            return this;

        if (type == typeof(HttpClient))
            return _instances[type] = new HttpClient(Http, false);

        //the recorder interface is served by the database recorder, as in NopStartup
        if (type == typeof(IGoPayExchangeRecorder))
            return _instances[type] = Get(typeof(GoPayExchangeRecorder));

        if (_substitutes.TryGetValue(type, out var substitute))
            return _instances[type] = Create(substitute);

        //every implementation of an interface of the plugin, as the container gives them to a constructor
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>) &&
            type.GetGenericArguments()[0] is { IsInterface: true } itemType && itemType.Assembly == typeof(GoPayDefaults).Assembly)
        {
            var implementations = itemType.Assembly.GetTypes()
                .Where(implementation => !implementation.IsAbstract && itemType.IsAssignableFrom(implementation))
                .OrderBy(implementation => implementation.Name)
                .Select(Get)
                .ToArray();
            var items = Array.CreateInstance(itemType, implementations.Length);
            implementations.CopyTo(items, 0);

            return _instances[type] = items;
        }

        //a service of nopCommerce is built when it is first called: the test container makes every service and every settings
        //class anew for each constructor that asks for it, so one IOrderProcessingService takes about half a second
        if (type.IsInterface && type.Assembly == typeof(IOrderProcessingService).Assembly)
            return _instances[type] = LazyService.Create(type, _serviceProvider);

        if (type.Assembly != typeof(GoPayDefaults).Assembly)
            return _instances[type] = _serviceProvider.GetRequiredService(type);

        if (type.IsAbstract || type.IsInterface)
            throw new InvalidOperationException($"{type.Name} cannot be built; give an instance with Use<{type.Name}>(...)");

        return _instances[type] = Create(type);
    }

    /// <summary>
    /// Use the passed instance wherever the type is asked for
    /// </summary>
    public GoPayTestContext Use<T>(T instance)
    {
        _instances[typeof(T)] = instance;

        return this;
    }

    /// <summary>
    /// Use a subclass wherever a class of the plugin is asked for. It is built on first use, from what the context has by then
    /// </summary>
    public GoPayTestContext Substitute<T, TSubstitute>() where TSubstitute : T
    {
        _substitutes[typeof(T)] = typeof(TSubstitute);

        return this;
    }

    /// <summary>
    /// Replace a class of the plugin with a Moq mock and get the mock to set it up.
    /// Every public method of the plugin services is virtual, so any of them can be set up; the others return default values
    /// (or run the real code with callBase)
    /// </summary>
    public Mock<T> Mock<T>(bool callBase = false) where T : class
    {
        var mock = typeof(T).IsInterface
            ? new Mock<T>()
            : new Mock<T>(GetConstructorArguments(typeof(T)));
        mock.CallBase = callBase;
        Use(mock.Object);

        return mock;
    }

    /// <summary>
    /// Build a new instance of a class of the plugin, not kept in the context (for example a controller or the payment method)
    /// </summary>
    public T Create<T>()
    {
        return (T)Create(typeof(T));
    }

    private object Create(Type type)
    {
        var constructor = type.GetConstructors().OrderByDescending(constructor => constructor.GetParameters().Length).FirstOrDefault()
            ?? throw new InvalidOperationException($"{type.Name} has no public constructor");

        return constructor.Invoke(GetConstructorArguments(type));
    }

    private object[] GetConstructorArguments(Type type)
    {
        var constructor = type.GetConstructors().OrderByDescending(constructor => constructor.GetParameters().Length).FirstOrDefault();

        return constructor?.GetParameters().Select(parameter => Get(parameter.ParameterType)).ToArray() ?? [];
    }
}

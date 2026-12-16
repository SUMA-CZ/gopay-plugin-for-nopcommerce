using AwesomeAssertions;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Nop.Core.Domain.Orders;
using Nop.Core.Domain.Payments;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Services.Orders;
using Nop.Services.Plugins;
using Nop.Services.ScheduleTasks;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// In the shop the classes of the plugin are built by the container, from what NopStartup registers.
/// A constructor parameter that is not registered would fail only at run time; this test finds it
/// </summary>
[TestFixture]
public class DependencyInjectionTests : GoPayTest
{
    [Test]
    public void ContainerBuildsEveryRegisteredServiceAndEveryEntryClassOfThePlugin()
    {
        //the registrations of the nopCommerce test container with the plugin's own added, as the shop has them
        IServiceCollection services = new ServiceCollection();
        foreach (var descriptor in GetService<IServiceCollection>())
            services.Insert(services.Count, descriptor);

        //its own memory cache: entries cached through this second container would never be cleared by the container of the other tests
        services.Replace(ServiceDescriptor.Singleton<IMemoryCache>(new MemoryCache(new MemoryCacheOptions())));
        var coreCount = services.Count;
        new NopStartup().ConfigureServices(services, new ConfigurationBuilder().Build());

        //not disposed: it shares other instances with the container of the other tests
        var scope = services.BuildServiceProvider().CreateScope();
        var pluginAssembly = typeof(GoPayDefaults).Assembly;
        var failures = new List<string>();

        foreach (var serviceType in services.Skip(coreCount).Select(descriptor => descriptor.ServiceType).Where(type => type.Assembly == pluginAssembly).Distinct())
        {
            try
            {
                scope.ServiceProvider.GetRequiredService(serviceType);
            }
            catch (Exception exception)
            {
                failures.Add($"{serviceType.Name}: {exception.Message}");
            }
        }

        //classes nopCommerce builds without a registration: the plugin, controllers, view components, schedule tasks, validators
        var entryTypes = pluginAssembly.GetTypes()
            .Where(type => type.IsClass && !type.IsAbstract && (typeof(IPlugin).IsAssignableFrom(type) ||
                typeof(ControllerBase).IsAssignableFrom(type) ||
                typeof(ViewComponent).IsAssignableFrom(type) ||
                typeof(IScheduleTask).IsAssignableFrom(type) ||
                typeof(IValidator).IsAssignableFrom(type)))
            .ToList();
        entryTypes.Should().Contain(typeof(GoPayPaymentMethod));

        foreach (var entryType in entryTypes)
        {
            try
            {
                ActivatorUtilities.CreateInstance(scope.ServiceProvider, entryType);
            }
            catch (Exception exception)
            {
                failures.Add($"{entryType.Name}: {exception.Message}");
            }
        }

        failures.Should().BeEmpty("every constructor parameter of the plugin's classes must be registered in NopStartup or be a service of nopCommerce");

        //nopCommerce's order processing service is built behind the plugin's proxy
        var orderProcessingService = scope.ServiceProvider.GetRequiredService<IOrderProcessingService>();
        orderProcessingService.Should().BeAssignableTo<GoPayOrderProcessingProxy>();
        orderProcessingService.CanRefundOffline(new Order { OrderTotal = 10M, PaymentStatus = PaymentStatus.Paid }).Should().BeTrue();
    }

    [Test]
    public void NoServiceIsReportedAsOverriddenBySeveralPlugins()
    {
        IServiceCollection services = new ServiceCollection();
        new NopStartup().ConfigureServices(services, new ConfigurationBuilder().Build());

        //nopCommerce's system warnings (CommonModelFactory.PreparePluginsOverrideSameInterfaceWarningModelAsync) report a service
        //type of nopCommerce or of a plugin registered more than once with an implementation type as overridden by several plugins
        services.Where(descriptor => descriptor.ServiceType.FullName?.StartsWith("Nop.", StringComparison.InvariantCulture) == true &&
                descriptor.ImplementationType?.Assembly == typeof(GoPayDefaults).Assembly)
            .GroupBy(descriptor => descriptor.ServiceType)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key.FullName)
            .Should().BeEmpty();
    }
}

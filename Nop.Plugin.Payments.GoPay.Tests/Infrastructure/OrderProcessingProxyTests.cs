using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Nop.Core.Domain.Orders;
using Nop.Plugin.Payments.GoPay.Infrastructure;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.Orders;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Infrastructure;

/// <summary>
/// The proxy in front of the order processing service the shop has registered: only "Refund" and "Partial refund" of a GoPay
/// order go to the plugin; everything else reaches the registered service unchanged
/// </summary>
[TestFixture]
public class OrderProcessingProxyTests
{
    private Mock<IOrderProcessingService> _registered;
    private Mock<GoPayRefundButtonService> _buttonService;

    [SetUp]
    public void SetUp()
    {
        _registered = new Mock<IOrderProcessingService>(MockBehavior.Strict);
        _buttonService = new Mock<GoPayRefundButtonService>(MockBehavior.Strict, null, null, null, null);
    }

    private IServiceProvider BuildContainer(Action<IServiceCollection> register)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_buttonService.Object);
        register(services);
        GoPayOrderProcessingProxy.Register(services);

        return services.BuildServiceProvider();
    }

    private static Order GoPayOrder()
    {
        return new Order { Id = 7, PaymentMethodSystemName = GoPayDefaults.SystemName, OrderTotal = 100M };
    }

    [Test]
    public void ProxyStandsInFrontOfTheRegisteredServiceWithItsLifetime()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => _registered.Object);
        services.AddSingleton(_buttonService.Object);

        GoPayOrderProcessingProxy.Register(services);

        var descriptor = services.Should().ContainSingle(item => item.ServiceType == typeof(IOrderProcessingService)).Subject;
        descriptor.Lifetime.Should().Be(ServiceLifetime.Scoped);
        using var scope = services.BuildServiceProvider().CreateScope();
        scope.ServiceProvider.GetRequiredService<IOrderProcessingService>().Should().BeAssignableTo<GoPayOrderProcessingProxy>();
    }

    [Test]
    public void NothingIsRegisteredWithoutARegisteredService()
    {
        var services = new ServiceCollection();

        GoPayOrderProcessingProxy.Register(services);

        services.Should().BeEmpty();
    }

    [Test]
    public async Task RefundsOfAGoPayOrderGoToThePluginWithTheRegisteredServiceForTheChecks()
    {
        var order = GoPayOrder();
        var service = BuildContainer(services => services.AddScoped(_ => _registered.Object)).GetRequiredService<IOrderProcessingService>();
        _buttonService.Setup(button => button.RefundAsync(_registered.Object, order)).ReturnsAsync(new List<string>());
        _buttonService.Setup(button => button.PartiallyRefundAsync(_registered.Object, order, 30M)).ReturnsAsync(new List<string> { "refused" });

        (await service.RefundAsync(order)).Should().BeEmpty();
        (await service.PartiallyRefundAsync(order, 30M)).Should().Equal("refused");

        _buttonService.VerifyAll();
    }

    [Test]
    public async Task RefundsOfAnotherPaymentMethodAndEveryOtherCallReachTheRegisteredService()
    {
        var order = new Order { Id = 8, PaymentMethodSystemName = "Payments.CheckMoneyOrder" };
        var goPayOrder = GoPayOrder();
        var service = BuildContainer(services => services.AddScoped(_ => _registered.Object)).GetRequiredService<IOrderProcessingService>();
        _registered.Setup(registered => registered.RefundAsync(order)).ReturnsAsync(new List<string> { "theirs" });
        _registered.Setup(registered => registered.PartiallyRefundAsync(order, 5M)).ReturnsAsync(new List<string>());
        _registered.Setup(registered => registered.CanRefundOffline(goPayOrder)).Returns(true);
        _registered.Setup(registered => registered.RefundOfflineAsync(goPayOrder)).Returns(Task.CompletedTask);

        (await service.RefundAsync(order)).Should().Equal("theirs");
        (await service.PartiallyRefundAsync(order, 5M)).Should().BeEmpty();
        service.CanRefundOffline(goPayOrder).Should().BeTrue();
        await service.RefundOfflineAsync(goPayOrder);

        _registered.VerifyAll();
        _buttonService.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ExceptionOfTheRegisteredServiceComesThroughAsItIs()
    {
        var order = new Order { Id = 9, PaymentMethodSystemName = "Payments.CheckMoneyOrder" };
        var service = BuildContainer(services => services.AddScoped(_ => _registered.Object)).GetRequiredService<IOrderProcessingService>();
        _registered.Setup(registered => registered.CanRefundOffline(order)).Throws(new InvalidOperationException("theirs"));
        _registered.Setup(registered => registered.RefundAsync(order)).ThrowsAsync(new InvalidOperationException("async"));

        var call = () => service.CanRefundOffline(order);
        var asyncCall = async () => await service.RefundAsync(order);

        call.Should().Throw<InvalidOperationException>().WithMessage("theirs");
        await asyncCall.Should().ThrowAsync<InvalidOperationException>().WithMessage("async");
    }

    [Test]
    public void RegisteredServiceIsTakenFromAnInstanceOrAFactory()
    {
        //one registered by its type, as nopCommerce registers its own, is in DependencyInjectionTests
        BuildContainer(services => services.AddSingleton(_registered.Object)).GetRequiredService<IOrderProcessingService>()
            .Should().BeAssignableTo<GoPayOrderProcessingProxy>();
        BuildContainer(services => services.AddTransient<IOrderProcessingService>(_ => _registered.Object)).GetRequiredService<IOrderProcessingService>()
            .Should().BeAssignableTo<GoPayOrderProcessingProxy>();
    }
}

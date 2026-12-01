using AwesomeAssertions;
using Moq;
using Nop.Core;
using Nop.Core.Domain.Customers;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Services.ScheduleTasks;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Events;

/// <summary>
/// The schedule task: it prunes the record of the exchanges, reads the event log as the built-in customer of background tasks
/// and fails when the event log could not be read
/// </summary>
[TestFixture]
public class EventLogTaskTests : EventsTest
{
    private Mock<GoPayEventService> _eventService;
    private Mock<IWorkContext> _workContext;

    [SetUp]
    public void SetUp()
    {
        //the work context of the test container is shared by all tests: the current customer is not changed there
        _workContext = new Mock<IWorkContext>();
        Context.Use(_workContext.Object);

        _eventService = Context.Mock<GoPayEventService>();
    }

    private static IRepository<GoPayExchange> Exchanges => GetService<IRepository<GoPayExchange>>();

    [Test]
    public void TaskIsRegisteredUnderTheTypeOfItsClass()
    {
        typeof(EventLogTask).Should().Implement<IScheduleTask>();
        GoPayDefaults.EventLogTask.Type.Should().Be(typeof(EventLogTask).FullName);
    }

    [Test]
    public async Task RunPrunesTheExchangesAndReadsTheEventLog()
    {
        await Exchanges.InsertAsync(new GoPayExchange { CreatedOnUtc = DateTime.UtcNow.AddDays(-GoPayDefaults.ExchangeRetentionDays - 1), Method = "GET", Path = "/old" }, false);
        await Exchanges.InsertAsync(new GoPayExchange { CreatedOnUtc = DateTime.UtcNow.AddDays(-1), Method = "GET", Path = "/new" }, false);

        await Context.Create<EventLogTask>().ExecuteAsync();

        (await Exchanges.Table.Select(exchange => exchange.Path).ToListAsync()).Should().Equal("/new");
        _eventService.Verify(service => service.ReadEventLogAsync(), Times.Once);
    }

    [Test]
    public async Task RunIsMadeAsTheBackgroundTaskCustomer()
    {
        var customerSetBeforeTheRead = false;
        _eventService.Setup(service => service.ReadEventLogAsync()).Returns(() =>
        {
            customerSetBeforeTheRead = _workContext.Invocations.Any(invocation => invocation.Method.Name == nameof(IWorkContext.SetCurrentCustomerAsync));

            return Task.CompletedTask;
        });

        await Context.Create<EventLogTask>().ExecuteAsync();

        customerSetBeforeTheRead.Should().BeTrue();
        _workContext.Verify(workContext => workContext.SetCurrentCustomerAsync(
            It.Is<Customer>(customer => customer.SystemName == NopCustomerDefaults.BackgroundTaskCustomerName)), Times.Once);
    }

    [Test]
    public async Task EventLogThatCouldNotBeReadFailsTheTask()
    {
        //nopCommerce sets the time of the last success of a task only when the task does not throw
        _eventService.Setup(service => service.ReadEventLogAsync()).ThrowsAsync(new NopException("The GoPay event log was not read completely"));

        var run = () => Context.Create<EventLogTask>().ExecuteAsync();

        await run.Should().ThrowAsync<NopException>();
    }
}

using AwesomeAssertions;
using Nop.Data;
using Nop.Plugin.Payments.GoPay.Domain;
using Nop.Plugin.Payments.GoPay.Services;
using Nop.Plugin.Payments.GoPay.Tests.Infrastructure;
using NUnit.Framework;

namespace Nop.Plugin.Payments.GoPay.Tests.Storage;

/// <summary>
/// An event is stored once by GoPay's event identifier, whichever channel brings it and however often
/// </summary>
[TestFixture]
public class EventRecordServiceTests : GoPayTest
{
    private const string EVENT_ID = "01ARZ3NDEKTSV4RRFFQ69G5FAV";

    private static IRepository<GoPayEvent> Events => GetService<IRepository<GoPayEvent>>();

    private static GoPayEvent NewEvent(string eventId = EVENT_ID, DateTime? occurredOnUtc = null, GoPayEventSource source = GoPayEventSource.EventLog)
    {
        return new GoPayEvent
        {
            EventId = eventId,
            Type = "payments.paid",
            OccurredOnUtc = occurredOnUtc ?? new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc),
            GoPayPaymentId = "300000001",
            Source = source,
            IsProduction = false,
            GoId = "8123456789"
        };
    }

    [Test]
    public async Task EventInsertedTwiceIsNewOnce()
    {
        var eventRecordService = Get<GoPayEventRecordService>();
        var first = NewEvent(source: GoPayEventSource.Webhook);
        var second = NewEvent();

        (await eventRecordService.TryInsertAsync(first)).Should().BeTrue();
        (await eventRecordService.TryInsertAsync(second)).Should().BeFalse();
        (await new GoPayTestContext(ServiceProvider).Get<GoPayEventRecordService>().TryInsertAsync(NewEvent())).Should().BeFalse();

        first.Id.Should().BePositive();
        second.Id.Should().Be(0);
        var stored = await Events.Table.SingleAsync();
        stored.Id.Should().Be(first.Id);
        stored.Source.Should().Be(GoPayEventSource.Webhook, "the event stays as the first channel brought it");
        stored.Type.Should().Be("payments.paid");
        stored.GoPayPaymentId.Should().Be("300000001");
        stored.GoPayRefundId.Should().BeNull();
        stored.GoId.Should().Be("8123456789");
        stored.ReceivedOnUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        stored.ProcessedOnUtc.Should().BeNull();
    }

    [Test]
    public async Task EventWithAnUnknownTypeIsStored()
    {
        var goPayEvent = NewEvent();
        goPayEvent.Type = "payments.something_new";
        goPayEvent.GoPayPaymentId = null;
        goPayEvent.GoPayRefundId = "R-1";

        (await Get<GoPayEventRecordService>().TryInsertAsync(goPayEvent)).Should().BeTrue();

        var stored = await Get<GoPayEventRecordService>().GetByEventIdAsync(EVENT_ID);
        stored.Type.Should().Be("payments.something_new");
        stored.GoPayRefundId.Should().Be("R-1");
    }

    [Test]
    public async Task InsertRefusedByTheUniqueIndexIsNotNew()
    {
        //task and webhook both found the event unseen; the other one inserts first
        var repository = new InterleavedRepository<GoPayEvent>(Events);
        var otherRequest = Get<GoPayEventRecordService>();
        var otherWasNew = false;
        repository.BeforeNextInsert(async () => otherWasNew = await otherRequest.TryInsertAsync(NewEvent(source: GoPayEventSource.Webhook)));

        (await new GoPayEventRecordService(repository.Object).TryInsertAsync(NewEvent())).Should().BeFalse();

        otherWasNew.Should().BeTrue();
        repository.Inserts.Should().Be(1, "it was decided by the refused insert, not by the read before it");
        (await Events.Table.SingleAsync()).Source.Should().Be(GoPayEventSource.Webhook);
    }

    [Test]
    public async Task ManyRequestsThatAllFoundTheEventUnseenStoreItOnce()
    {
        //every request reads "not seen" and only then the next one starts; the last one inserts first
        const int requests = 20;
        var repository = new InterleavedRepository<GoPayEvent>(Events);
        var eventRecordService = new GoPayEventRecordService(repository.Object);
        var results = new List<bool>();
        var started = 1;
        repository.BeforeInsert = async () =>
        {
            if (started++ < requests)
                results.Add(await eventRecordService.TryInsertAsync(NewEvent()));
        };

        results.Add(await eventRecordService.TryInsertAsync(NewEvent()));

        results.Should().HaveCount(requests);
        results.Count(isNew => isNew).Should().Be(1);
        (await Events.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task EventStartedManyTimesTogetherIsNewOnce()
    {
        //not a proof of safety under parallel calls: the single connection of the test database serializes them
        var results = await Task.WhenAll(Enumerable.Range(0, 30)
            .Select(_ => new GoPayTestContext(ServiceProvider).Get<GoPayEventRecordService>().TryInsertAsync(NewEvent())));

        results.Count(isNew => isNew).Should().Be(1);
        (await Events.Table.CountAsync()).Should().Be(1);
    }

    [Test]
    public async Task InsertThatFailsForAnotherReasonIsRethrown()
    {
        var repository = new InterleavedRepository<GoPayEvent>(Events)
        {
            BeforeInsert = () => throw new InvalidOperationException("the database is away")
        };

        await FluentActions.Awaiting(() => new GoPayEventRecordService(repository.Object).TryInsertAsync(NewEvent()))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("the database is away");

        (await Events.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task EventNeedsAnIdentifier()
    {
        var eventRecordService = Get<GoPayEventRecordService>();

        await FluentActions.Awaiting(() => eventRecordService.TryInsertAsync(null)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => eventRecordService.TryInsertAsync(NewEvent(eventId: " "))).Should().ThrowAsync<ArgumentException>();
        (await eventRecordService.GetByEventIdAsync(null)).Should().BeNull();
        (await eventRecordService.GetByEventIdAsync("unknown")).Should().BeNull();
        (await Events.Table.CountAsync()).Should().Be(0);
    }

    [Test]
    public async Task TimeTheEventWasReceivedIsKeptWhenTheCallerGivesIt()
    {
        var goPayEvent = NewEvent();
        goPayEvent.ReceivedOnUtc = new DateTime(2026, 11, 30, 8, 0, 0, DateTimeKind.Utc);

        await Get<GoPayEventRecordService>().TryInsertAsync(goPayEvent);

        (await Events.Table.SingleAsync()).ReceivedOnUtc.Should().Be(new DateTime(2026, 11, 30, 8, 0, 0));
    }

    [Test]
    public async Task UnprocessedEventsComeOldestFirstUntilTheyAreMarkedProcessed()
    {
        var eventRecordService = Get<GoPayEventRecordService>();
        var start = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        await eventRecordService.TryInsertAsync(NewEvent("E-3", start.AddMinutes(3)));
        await eventRecordService.TryInsertAsync(NewEvent("E-1", start.AddMinutes(1)));
        await eventRecordService.TryInsertAsync(NewEvent("E-2b", start.AddMinutes(2)));
        await eventRecordService.TryInsertAsync(NewEvent("E-2a", start.AddMinutes(2)));

        (await eventRecordService.GetUnprocessedAsync()).Select(goPayEvent => goPayEvent.EventId)
            .Should().Equal("E-1", "E-2b", "E-2a", "E-3");

        //an event that could not be processed stays and is offered again (NOT-5)
        var unprocessed = await eventRecordService.GetUnprocessedAsync();
        await eventRecordService.MarkProcessedAsync(unprocessed[0]);
        await eventRecordService.MarkProcessedAsync(unprocessed[3]);

        (await eventRecordService.GetUnprocessedAsync()).Select(goPayEvent => goPayEvent.EventId).Should().Equal("E-2b", "E-2a");
        (await new GoPayTestContext(ServiceProvider).Get<GoPayEventRecordService>().GetUnprocessedAsync()).Should().HaveCount(2);
        (await eventRecordService.GetByEventIdAsync("E-1")).ProcessedOnUtc.Should().NotBeNull();
        (await eventRecordService.GetByEventIdAsync("E-2a")).ProcessedOnUtc.Should().BeNull();
        (await Events.Table.CountAsync()).Should().Be(4, "processed events stay, so that they are not processed again");
    }

    [Test]
    public async Task ProcessedEventKeepsTheTimeOfItsFirstProcessing()
    {
        var eventRecordService = Get<GoPayEventRecordService>();
        var goPayEvent = NewEvent();
        await eventRecordService.TryInsertAsync(goPayEvent);

        await eventRecordService.MarkProcessedAsync(goPayEvent);
        var processedOnUtc = (await eventRecordService.GetByEventIdAsync(EVENT_ID)).ProcessedOnUtc;
        processedOnUtc.Should().NotBeNull();
        processedOnUtc.Value.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));

        await Task.Delay(20);
        await eventRecordService.MarkProcessedAsync(await eventRecordService.GetByEventIdAsync(EVENT_ID));
        (await eventRecordService.GetByEventIdAsync(EVENT_ID)).ProcessedOnUtc.Should().Be(processedOnUtc);

        (await eventRecordService.TryInsertAsync(NewEvent())).Should().BeFalse("a processed event is still a seen event");
        await FluentActions.Awaiting(() => eventRecordService.MarkProcessedAsync(null)).Should().ThrowAsync<ArgumentNullException>();
    }
}

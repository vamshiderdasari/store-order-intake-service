using Core.Events;
using Infrastructure.Events;

namespace Infrastructure.Tests.Events;

public sealed class InMemoryEventPublisherTests
{
    [Fact]
    public async Task RepeatedPublishSuppressesDuplicateEventId()
    {
        var publisher = new InMemoryEventPublisher();
        var eventItem = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        await publisher.PublishAsync(eventItem);
        await publisher.PublishAsync(eventItem);

        Assert.Single(publisher.PublishedEvents);
    }

    [Fact]
    public async Task FirstPublishStoresEvent()
    {
        var publisher = new InMemoryEventPublisher();
        var eventItem = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        await publisher.PublishAsync(eventItem);

        Assert.Equal(eventItem, Assert.Single(publisher.PublishedEvents));
    }

    [Fact]
    public async Task DistinctEventIdsPublishSeparately()
    {
        var publisher = new InMemoryEventPublisher();
        var first = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));
        var second = DecisionEvent.Accepted(
            "m-2",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        await publisher.PublishAsync(first);
        await publisher.PublishAsync(second);

        Assert.Equal(2, publisher.PublishedEvents.Count);
    }
}

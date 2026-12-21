using Core.Events;

namespace Infrastructure.Events;

public sealed class InMemoryEventPublisher : IEventPublisher
{
    private readonly object _sync = new();
    private readonly HashSet<string> _publishedEventIds = new(StringComparer.Ordinal);

    public IReadOnlyList<DecisionEvent> PublishedEvents
    {
        get
        {
            lock (_sync)
            {
                return _publishedEvents.ToArray();
            }
        }
    }

    private readonly List<DecisionEvent> _publishedEvents = new();

    public Task PublishAsync(
        DecisionEvent decisionEvent,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            if (!_publishedEventIds.Add(decisionEvent.EventId))
            {
                return Task.CompletedTask;
            }

            _publishedEvents.Add(decisionEvent);
        }

        return Task.CompletedTask;
    }
}

using Core.Events;

namespace Infrastructure.Events;

/// <summary>
/// Stores published decisions in memory and suppresses repeated event identifiers.
/// </summary>
public sealed class InMemoryEventPublisher : IEventPublisher
{
    private readonly object _sync = new();
    private readonly HashSet<string> _publishedEventIds = new(StringComparer.Ordinal);

    /// <summary>Gets a snapshot of decisions accepted by this publisher.</summary>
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

    /// <summary>Publishes an event once per stable event identifier.</summary>
    public Task PublishAsync(
        DecisionEvent decisionEvent,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            // Retries use the same event ID, so only the first delivery is observable.
            if (!_publishedEventIds.Add(decisionEvent.EventId))
            {
                return Task.CompletedTask;
            }

            _publishedEvents.Add(decisionEvent);
        }

        return Task.CompletedTask;
    }
}

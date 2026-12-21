namespace Core.Events;

public interface IEventPublisher
{
    Task PublishAsync(DecisionEvent decisionEvent, CancellationToken cancellationToken = default);
}

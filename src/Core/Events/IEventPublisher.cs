namespace Core.Events;

/// <summary>Publishes decision events through a replaceable delivery mechanism.</summary>
public interface IEventPublisher
{
    /// <summary>Publishes one decision event using its stable event identifier.</summary>
    Task PublishAsync(DecisionEvent decisionEvent, CancellationToken cancellationToken = default);
}

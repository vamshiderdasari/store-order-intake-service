namespace Infrastructure.Outbox;

/// <summary>Represents a persisted decision event and its delivery state.</summary>
public sealed record OutboxRow(
    string EventId,
    string DecisionId,
    string EventType,
    string SerializedEvent,
    string DeliveryStatus,
    int Attempts,
    string? LastError);

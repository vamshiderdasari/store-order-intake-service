namespace Infrastructure.Outbox;

public sealed record OutboxRow(
    string EventId,
    string DecisionId,
    string EventType,
    string SerializedEvent,
    string DeliveryStatus,
    int Attempts,
    string? LastError);

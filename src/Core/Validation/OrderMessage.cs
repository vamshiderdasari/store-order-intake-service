namespace Core.Validation;

/// <summary>Represents a versioned OMS message and its order payload.</summary>
public sealed record OrderMessage(
    string MessageId,
    string Type,
    string OrderId,
    int Version,
    DateTimeOffset SentAt,
    OrderPayload Payload);

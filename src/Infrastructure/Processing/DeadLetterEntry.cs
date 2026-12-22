namespace Infrastructure.Processing;

/// <summary>Preserves raw input that cannot be correlated to an order decision.</summary>
public sealed record DeadLetterEntry(
    string RawJson,
    string Reason);

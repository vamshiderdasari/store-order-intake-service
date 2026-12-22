using Core.Events;

namespace Infrastructure.Processing;

/// <summary>
/// Returns processing status, any saved decision, and optional correlation context.
/// </summary>
public sealed record ProcessingResult(
    string Status,
    DecisionEvent? Decision,
    string? DeadLetterReason,
    string? MessageId = null,
    string? OrderId = null,
    int? Version = null);

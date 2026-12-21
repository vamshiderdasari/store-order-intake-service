using Core.Events;

namespace Infrastructure.Processing;

public sealed record ProcessingResult(
    string Status,
    DecisionEvent? Decision,
    string? DeadLetterReason);

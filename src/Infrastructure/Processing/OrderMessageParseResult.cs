namespace Infrastructure.Processing;

/// <summary>
/// Separates correlatable messages from raw inputs requiring dead-lettering.
/// </summary>
public sealed record OrderMessageParseResult(
    IReadOnlyList<ParsedOrderMessage> Messages,
    IReadOnlyList<DeadLetterEntry> DeadLetters);

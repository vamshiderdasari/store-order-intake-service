namespace Infrastructure.Processing;

public sealed record OrderMessageParseResult(
    IReadOnlyList<ParsedOrderMessage> Messages,
    IReadOnlyList<DeadLetterEntry> DeadLetters);

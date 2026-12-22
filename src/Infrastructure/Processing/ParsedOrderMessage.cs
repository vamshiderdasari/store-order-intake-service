using Core.Validation;

namespace Infrastructure.Processing;

/// <summary>Pairs a parsed OMS message with its raw JSON and nonfatal parse details.</summary>
public sealed record ParsedOrderMessage(
    string RawJson,
    OrderMessage Message,
    IReadOnlyList<string> ParseDetails);

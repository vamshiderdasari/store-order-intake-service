using Core.Validation;

namespace Infrastructure.Processing;

public sealed record ParsedOrderMessage(
    string RawJson,
    OrderMessage Message,
    IReadOnlyList<string> ParseDetails);

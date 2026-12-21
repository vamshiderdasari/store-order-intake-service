namespace Core.Validation;

public sealed record ValidationResult(
    bool IsValid,
    IReadOnlyList<string> Details,
    OrderMessage? NormalizedMessage);

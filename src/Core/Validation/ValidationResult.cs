namespace Core.Validation;

/// <summary>Contains validation status, discovered details, and normalized input.</summary>
public sealed record ValidationResult(
    bool IsValid,
    IReadOnlyList<string> Details,
    OrderMessage? NormalizedMessage);

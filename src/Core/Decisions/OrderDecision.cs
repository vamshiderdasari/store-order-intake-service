namespace Core.Decisions;

/// <summary>Represents whether an order passed evaluation and its applicable reasons.</summary>
public sealed record OrderDecision(
    bool Accepted,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<string> ValidationDetails);

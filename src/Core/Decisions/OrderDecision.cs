namespace Core.Decisions;

public sealed record OrderDecision(
    bool Accepted,
    IReadOnlyList<string> ReasonCodes,
    IReadOnlyList<string> ValidationDetails);

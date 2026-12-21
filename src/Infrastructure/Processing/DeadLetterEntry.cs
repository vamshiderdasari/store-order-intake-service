namespace Infrastructure.Processing;

public sealed record DeadLetterEntry(
    string RawJson,
    string Reason);

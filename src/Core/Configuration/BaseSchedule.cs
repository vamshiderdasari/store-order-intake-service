namespace Core.Configuration;

public sealed record BaseSchedule(
    DateOnly EffectiveFrom,
    IReadOnlyDictionary<DayOfWeek, DayCapacity> Days);

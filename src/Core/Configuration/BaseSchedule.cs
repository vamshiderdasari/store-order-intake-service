namespace Core.Configuration;

/// <summary>Defines weekday capacity limits from an effective date onward.</summary>
public sealed record BaseSchedule(
    DateOnly EffectiveFrom,
    IReadOnlyDictionary<DayOfWeek, DayCapacity> Days);

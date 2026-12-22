namespace Core.Configuration;

/// <summary>Defines a store's time zone, carriers, and date-based capacity rules.</summary>
public sealed record StoreConfiguration(
    string StoreId,
    string TimeZone,
    IReadOnlyList<string> Carriers,
    IReadOnlyList<BaseSchedule> BaseSchedules,
    IReadOnlyList<CapacityOverride> Overrides,
    IReadOnlyList<StoreShutOff> ShutOffs);

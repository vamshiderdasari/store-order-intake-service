namespace Core.Configuration;

public sealed record StoreConfiguration(
    string StoreId,
    string TimeZone,
    IReadOnlyList<string> Carriers,
    IReadOnlyList<BaseSchedule> BaseSchedules,
    IReadOnlyList<CapacityOverride> Overrides,
    IReadOnlyList<StoreShutOff> ShutOffs);

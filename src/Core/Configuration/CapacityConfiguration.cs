namespace Core.Configuration;

public sealed record CapacityConfiguration(
    IReadOnlyList<StoreConfiguration> Stores,
    IReadOnlyList<CarrierConfiguration> Carriers);

namespace Core.Configuration;

/// <summary>Contains the configured stores and carriers used by capacity decisions.</summary>
public sealed record CapacityConfiguration(
    IReadOnlyList<StoreConfiguration> Stores,
    IReadOnlyList<CarrierConfiguration> Carriers);

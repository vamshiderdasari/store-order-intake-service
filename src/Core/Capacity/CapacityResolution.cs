namespace Core.Capacity;

/// <summary>Holds the resolved order and item limits for one store and ship date.</summary>
public sealed record CapacityResolution(
    string StoreId,
    DateOnly ShipDate,
    int MaxOrders,
    int MaxItems,
    string Source);

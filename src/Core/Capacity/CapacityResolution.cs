namespace Core.Capacity;

public sealed record CapacityResolution(
    string StoreId,
    DateOnly ShipDate,
    int MaxOrders,
    int MaxItems,
    string Source);

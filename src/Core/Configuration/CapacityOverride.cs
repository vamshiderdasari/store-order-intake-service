namespace Core.Configuration;

public sealed record CapacityOverride(
    DateOnly Date,
    int MaxOrders,
    int MaxItems,
    string Reason);

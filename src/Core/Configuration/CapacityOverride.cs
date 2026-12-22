namespace Core.Configuration;

/// <summary>Defines replacement capacity limits for one exact date.</summary>
public sealed record CapacityOverride(
    DateOnly Date,
    int MaxOrders,
    int MaxItems,
    string Reason);

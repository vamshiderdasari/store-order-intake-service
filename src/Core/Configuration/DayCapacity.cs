namespace Core.Configuration;

/// <summary>Stores the order and item limits for a weekday.</summary>
public sealed record DayCapacity(int MaxOrders, int MaxItems);

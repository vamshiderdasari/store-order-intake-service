namespace Core.Validation;

/// <summary>Contains the store, carrier, ship date, and items for an order.</summary>
public sealed record OrderPayload(
    string StoreId,
    string Carrier,
    DateOnly ShipDate,
    IReadOnlyList<OrderItem> Items);

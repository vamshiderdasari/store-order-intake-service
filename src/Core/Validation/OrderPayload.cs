namespace Core.Validation;

public sealed record OrderPayload(
    string StoreId,
    string Carrier,
    DateOnly ShipDate,
    IReadOnlyList<OrderItem> Items);

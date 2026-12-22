namespace Core.Validation;

/// <summary>Represents one SKU and its requested quantity.</summary>
public sealed record OrderItem(string Sku, int Qty);

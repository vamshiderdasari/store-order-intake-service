using Core.Configuration;

namespace Core.Validation;

/// <summary>Validates OMS messages and normalizes repeated SKU quantities.</summary>
public sealed class OrderMessageValidator
{
    private readonly CapacityConfiguration _configuration;

    /// <summary>Creates a validator against the known store and carrier configuration.</summary>
    public OrderMessageValidator(CapacityConfiguration configuration)
    {
        _configuration = configuration;
    }

    /// <summary>
    /// Collects message validation errors and returns normalized input when valid.
    /// </summary>
    public ValidationResult Validate(OrderMessage message)
    {
        var details = new List<string>();

        if (string.IsNullOrWhiteSpace(message.MessageId))
        {
            details.Add("messageId: required");
        }

        if (string.IsNullOrWhiteSpace(message.OrderId))
        {
            details.Add("orderId: required");
        }

        if (!string.Equals(message.Type, "OrderCreated", StringComparison.Ordinal) &&
            !string.Equals(message.Type, "OrderUpdated", StringComparison.Ordinal))
        {
            details.Add("type: must be OrderCreated or OrderUpdated");
        }

        if (message.Version <= 0)
        {
            details.Add("version: must be positive");
        }

        if (message.SentAt == default)
        {
            details.Add("sentAt: required");
        }
        else if (message.SentAt.Offset != TimeSpan.Zero)
        {
            details.Add("sentAt: must be a UTC instant");
        }

        if (string.IsNullOrWhiteSpace(message.Payload?.StoreId))
        {
            details.Add("payload.storeId: required");
        }
        else if (_configuration.Stores.All(store =>
                     !string.Equals(store.StoreId, message.Payload.StoreId, StringComparison.Ordinal)))
        {
            details.Add("payload.storeId: unknown configured store");
        }

        if (string.IsNullOrWhiteSpace(message.Payload?.Carrier))
        {
            details.Add("payload.carrier: required");
        }
        else if (_configuration.Carriers.All(carrier =>
                     !string.Equals(carrier.CarrierCode, message.Payload.Carrier, StringComparison.Ordinal)))
        {
            details.Add("payload.carrier: unknown configured carrier");
        }

        if (message.Payload is null)
        {
            details.Add("payload: required");
        }
        else if (message.Payload.ShipDate == default)
        {
            details.Add("payload.shipDate: required");
        }

        var normalizedItems = new Dictionary<string, int>(StringComparer.Ordinal);
        if (message.Payload?.Items is null || message.Payload.Items.Count == 0)
        {
            details.Add("payload.items: must contain at least one item");
        }
        else
        {
            foreach (var item in message.Payload.Items)
            {
                if (item is null || string.IsNullOrWhiteSpace(item.Sku))
                {
                    details.Add("payload.items.sku: required");
                    continue;
                }

                if (item.Qty <= 0)
                {
                    details.Add($"payload.items[{item.Sku}].qty: must be positive");
                }
                else
                {
                    normalizedItems[item.Sku] =
                        normalizedItems.GetValueOrDefault(item.Sku) + item.Qty;
                }
            }
        }

        if (details.Count > 0)
        {
            return new ValidationResult(false, details, null);
        }

        if (message.Payload is null)
        {
            return new ValidationResult(false, details, null);
        }

        var normalized = message with
        {
            Payload = message.Payload with
            {
                Items = normalizedItems
                    .Select(pair => new OrderItem(pair.Key, pair.Value))
                    .OrderBy(item => item.Sku, StringComparer.Ordinal)
                    .ToArray()
            }
        };

        return new ValidationResult(true, Array.Empty<string>(), normalized);
    }
}

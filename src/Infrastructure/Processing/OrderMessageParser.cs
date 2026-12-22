using System.Globalization;
using System.Text.Json;
using Core.Validation;

namespace Infrastructure.Processing;

/// <summary>
/// Parses single OMS messages or ordered batches and identifies uncorrelatable input.
/// </summary>
public sealed class OrderMessageParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    /// <summary>
    /// Parses JSON while preserving correlated validation failures for decision processing.
    /// </summary>
    public OrderMessageParseResult Parse(string input, bool allowBatch = true)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return new OrderMessageParseResult(
                Array.Empty<ParsedOrderMessage>(),
                new[] { new DeadLetterEntry(string.Empty, "input: unreadable JSON") });
        }

        try
        {
            using var document = JsonDocument.Parse(input);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array && !allowBatch)
            {
                return new OrderMessageParseResult(
                    Array.Empty<ParsedOrderMessage>(),
                    new[] { new DeadLetterEntry(input, "message: expected a single JSON object") });
            }

            var elements = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray().ToArray()
                : new[] { root };

            var parsed = new List<ParsedOrderMessage>();
            var deadLetters = new List<DeadLetterEntry>();

            foreach (var element in elements)
            {
                var raw = element.GetRawText();
                if (element.ValueKind != JsonValueKind.Object)
                {
                    deadLetters.Add(new DeadLetterEntry(raw, "message: unreadable JSON"));
                    continue;
                }

                var messageId = ReadString(element, "messageId");
                var orderId = ReadString(element, "orderId");
                if (string.IsNullOrWhiteSpace(messageId) ||
                    string.IsNullOrWhiteSpace(orderId))
                {
                    // Without both identifiers the service cannot save a correlatable decision.
                    deadLetters.Add(new DeadLetterEntry(
                        raw,
                        "messageId and orderId are required"));
                    continue;
                }

                var parseDetails = new List<string>();
                try
                {
                    // Correlated field errors proceed to INVALID_MESSAGE validation; missing
                    // identifiers are dead-lettered because no decision can be keyed to them.
                    var message = JsonSerializer.Deserialize<OrderMessage>(
                        raw,
                        Options);
                    if (message is null)
                    {
                        parsed.Add(new ParsedOrderMessage(
                            raw,
                            CreateFallbackMessage(element),
                            new[] { "message: could not be parsed" }));
                        continue;
                    }

                    var payload = message.Payload;
                    if (payload is null)
                    {
                        parsed.Add(new ParsedOrderMessage(
                            raw,
                            message with
                            {
                                Payload = new OrderPayload(
                                    string.Empty,
                                    string.Empty,
                                    default,
                                    Array.Empty<OrderItem>())
                            },
                            Array.Empty<string>()));
                    }
                    else
                    {
                        parsed.Add(new ParsedOrderMessage(
                            raw,
                            message,
                            Array.Empty<string>()));
                    }
                }
                catch (JsonException exception)
                {
                    parseDetails.Add(
                        $"message: field type or format could not be parsed ({exception.Message})");
                    parsed.Add(new ParsedOrderMessage(
                        raw,
                        CreateFallbackMessage(element),
                        parseDetails));
                }
            }

            return new OrderMessageParseResult(parsed, deadLetters);
        }
        catch (JsonException exception)
        {
            return new OrderMessageParseResult(
                Array.Empty<ParsedOrderMessage>(),
                new[] { new DeadLetterEntry(input, $"input: unreadable JSON ({exception.Message})") });
        }
    }

    private static string ReadString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }

    private static OrderMessage CreateFallbackMessage(JsonElement element)
    {
        var messageId = ReadString(element, "messageId");
        var orderId = ReadString(element, "orderId");
        var type = ReadString(element, "type");

        var version = 0;
        if (element.TryGetProperty("version", out var versionElement) &&
            versionElement.ValueKind == JsonValueKind.Number)
        {
            versionElement.TryGetInt32(out version);
        }

        var sentAt = default(DateTimeOffset);
        if (element.TryGetProperty("sentAt", out var sentAtElement) &&
            sentAtElement.ValueKind == JsonValueKind.String &&
            DateTimeOffset.TryParse(
                sentAtElement.GetString(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsedSentAt))
        {
            sentAt = parsedSentAt.ToUniversalTime();
        }

        var storeId = string.Empty;
        var carrier = string.Empty;
        var shipDate = default(DateOnly);
        var items = new List<OrderItem>();

        if (element.TryGetProperty("payload", out var payloadElement) &&
            payloadElement.ValueKind == JsonValueKind.Object)
        {
            storeId = ReadString(payloadElement, "storeId");
            carrier = ReadString(payloadElement, "carrier");

            if (payloadElement.TryGetProperty("shipDate", out var shipDateElement) &&
                shipDateElement.ValueKind == JsonValueKind.String &&
                DateOnly.TryParseExact(
                    shipDateElement.GetString(),
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var parsedShipDate))
            {
                shipDate = parsedShipDate;
            }

            if (payloadElement.TryGetProperty("items", out var itemsElement) &&
                itemsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var itemElement in itemsElement.EnumerateArray())
                {
                    if (itemElement.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var sku = ReadString(itemElement, "sku");
                    var qty = 0;
                    if (itemElement.TryGetProperty("qty", out var qtyElement) &&
                        qtyElement.ValueKind == JsonValueKind.Number)
                    {
                        qtyElement.TryGetInt32(out qty);
                    }

                    items.Add(new OrderItem(sku, qty));
                }
            }
        }

        return new OrderMessage(
            messageId,
            type,
            orderId,
            version,
            sentAt,
            new OrderPayload(storeId, carrier, shipDate, items));
    }
}

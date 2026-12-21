using System.Text.Json;
using Core.Validation;

namespace Infrastructure.Processing;

public sealed class OrderMessageParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public OrderMessageParseResult Parse(string input)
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
                    deadLetters.Add(new DeadLetterEntry(
                        raw,
                        "messageId and orderId are required"));
                    continue;
                }

                try
                {
                    var message = JsonSerializer.Deserialize<OrderMessage>(
                        raw,
                        Options);
                    if (message is null)
                    {
                        deadLetters.Add(new DeadLetterEntry(raw, "message: unreadable JSON"));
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
                            }));
                    }
                    else
                    {
                        parsed.Add(new ParsedOrderMessage(raw, message));
                    }
                }
                catch (JsonException exception)
                {
                    deadLetters.Add(new DeadLetterEntry(
                        raw,
                        $"message: unreadable JSON ({exception.Message})"));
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
}

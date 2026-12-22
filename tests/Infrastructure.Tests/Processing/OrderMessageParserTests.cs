using Infrastructure.Processing;

namespace Infrastructure.Tests.Processing;

public sealed class OrderMessageParserTests
{
    [Fact]
    public void ParseReadsSingleMessage()
    {
        var json =
            """
            {
              "messageId": "m-1",
              "type": "OrderCreated",
              "orderId": "O-1",
              "version": 1,
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "2026-11-23",
                "items": [{ "sku": "SKU-1", "qty": 1 }]
              }
            }
            """;

        var result = new OrderMessageParser().Parse(json);

        var message = Assert.Single(result.Messages);
        Assert.Equal("m-1", message.Message.MessageId);
        Assert.Empty(result.DeadLetters);
    }

    [Fact]
    public void ParseReadsOrderedFixtureBatch()
    {
        var json =
            """
            [
              { "messageId": "m-1", "orderId": "O-1", "type": "OrderCreated", "version": 1, "sentAt": "2026-11-22T14:00:00Z", "payload": { "storeId": "101", "carrier": "PARCEL", "shipDate": "2026-11-23", "items": [] } },
              { "messageId": "m-2", "orderId": "O-2", "type": "OrderCreated", "version": 1, "sentAt": "2026-11-22T14:00:00Z", "payload": { "storeId": "101", "carrier": "PARCEL", "shipDate": "2026-11-23", "items": [] } }
            ]
            """;

        var result = new OrderMessageParser().Parse(json);

        Assert.Equal(new[] { "m-1", "m-2" }, result.Messages.Select(item => item.Message.MessageId));
        Assert.Empty(result.DeadLetters);
    }

    [Fact]
    public void ParseDeadLettersMissingCorrelation()
    {
        var result = new OrderMessageParser().Parse(
            """{ "type": "OrderCreated", "version": 1 }""");

        Assert.Empty(result.Messages);
        var deadLetter = Assert.Single(result.DeadLetters);
        Assert.Contains("messageId", deadLetter.Reason);
        Assert.Contains("orderId", deadLetter.Reason);
    }

    [Fact]
    public void ParseDeadLettersUnreadableInput()
    {
        var result = new OrderMessageParser().Parse("{");

        Assert.Empty(result.Messages);
        Assert.Single(result.DeadLetters);
    }

    [Fact]
    public void ParseBadFieldTypesAsCorrelatableInvalidMessage()
    {
        var json =
            """
            {
              "messageId": "m-bad",
              "orderId": "O-bad",
              "type": "OrderCreated",
              "version": 1,
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "bad-date",
                "items": [{ "sku": "SKU-1", "qty": "many" }]
              }
            }
            """;

        var result = new OrderMessageParser().Parse(json);

        Assert.Empty(result.DeadLetters);
        var parsed = Assert.Single(result.Messages);
        Assert.Equal("m-bad", parsed.Message.MessageId);
        Assert.Equal("O-bad", parsed.Message.OrderId);
        Assert.Contains(parsed.ParseDetails,
            detail => detail.Contains("field type or format", StringComparison.OrdinalIgnoreCase));
    }
}

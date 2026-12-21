using Core.Events;
using System.Text.Json;

namespace Core.Tests.Events;

public sealed class DecisionEventTests
{
    private static readonly DateTimeOffset CreatedAt =
        new(2026, 11, 22, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AcceptedEventSerializesAndHasStableIdentity()
    {
        var first = DecisionEvent.Accepted("m-1", "O-1", 1, CreatedAt);
        var repeated = DecisionEvent.Accepted("m-1", "O-1", 1, CreatedAt);

        Assert.Equal(first.EventId, repeated.EventId);
        Assert.Equal("OrderAccepted", first.EventType);

        using var document = JsonDocument.Parse(first.Serialize());
        Assert.Equal("accepted", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("m-1", document.RootElement.GetProperty("messageId").GetString());
    }

    [Fact]
    public void RejectedEventSerializesReasonCodesAndValidationDetails()
    {
        var rejection = DecisionEvent.Rejected(
            "m-15",
            "O-9999",
            1,
            new[] { "INVALID_MESSAGE" },
            new[] { "payload.storeId: unknown configured store", "payload.items[100-999].qty: must be positive" },
            CreatedAt);

        Assert.Equal("OrderRejected", rejection.EventType);
        Assert.Equal("rejected", rejection.Outcome);

        using var document = JsonDocument.Parse(rejection.Serialize());
        Assert.Contains(
            "INVALID_MESSAGE",
            document.RootElement.GetProperty("reasonCodes").EnumerateArray()
                .Select(element => element.GetString()));
        Assert.Equal(2, document.RootElement.GetProperty("validationDetails").GetArrayLength());
    }

    [Fact]
    public void DifferentDecisionIdsRemainDistinct()
    {
        var first = DecisionEvent.Accepted("m-1", "O-1", 1, CreatedAt);
        var second = DecisionEvent.Accepted("m-2", "O-1", 1, CreatedAt);

        Assert.NotEqual(first.EventId, second.EventId);
    }
}

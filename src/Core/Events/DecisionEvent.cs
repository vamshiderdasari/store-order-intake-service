using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Core.Events;

public sealed record DecisionEvent
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    [JsonPropertyName("decisionId")]
    public required string DecisionId { get; init; }

    [JsonPropertyName("eventId")]
    public required string EventId { get; init; }

    [JsonPropertyName("eventType")]
    public required string EventType { get; init; }

    [JsonPropertyName("messageId")]
    public required string MessageId { get; init; }

    [JsonPropertyName("orderId")]
    public required string OrderId { get; init; }

    [JsonPropertyName("version")]
    public required int EvaluatedVersion { get; init; }

    [JsonPropertyName("status")]
    public required string Outcome { get; init; }

    [JsonPropertyName("reasonCodes")]
    public required IReadOnlyList<string> ReasonCodes { get; init; }

    [JsonPropertyName("validationDetails")]
    public required IReadOnlyList<string> ValidationDetails { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }

    public string Serialize()
    {
        return JsonSerializer.Serialize(this, JsonOptions);
    }

    public static DecisionEvent Accepted(
        string messageId,
        string orderId,
        int evaluatedVersion,
        DateTimeOffset createdAt)
    {
        var identity = CreateIdentity(messageId, orderId, evaluatedVersion, "accepted");
        return new DecisionEvent
        {
            DecisionId = identity,
            EventId = identity,
            EventType = "OrderAccepted",
            MessageId = messageId,
            OrderId = orderId,
            EvaluatedVersion = evaluatedVersion,
            Outcome = "accepted",
            ReasonCodes = Array.Empty<string>(),
            ValidationDetails = Array.Empty<string>(),
            CreatedAt = createdAt
        };
    }

    public static DecisionEvent Rejected(
        string messageId,
        string orderId,
        int evaluatedVersion,
        IReadOnlyList<string> reasonCodes,
        IReadOnlyList<string> validationDetails,
        DateTimeOffset createdAt)
    {
        var identity = CreateIdentity(messageId, orderId, evaluatedVersion, "rejected");
        return new DecisionEvent
        {
            DecisionId = identity,
            EventId = identity,
            EventType = "OrderRejected",
            MessageId = messageId,
            OrderId = orderId,
            EvaluatedVersion = evaluatedVersion,
            Outcome = "rejected",
            ReasonCodes = reasonCodes,
            ValidationDetails = validationDetails,
            CreatedAt = createdAt
        };
    }

    private static string CreateIdentity(
        string messageId,
        string orderId,
        int evaluatedVersion,
        string outcome)
    {
        var bytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(
                $"{messageId}\n{orderId}\n{evaluatedVersion}\n{outcome}"));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}

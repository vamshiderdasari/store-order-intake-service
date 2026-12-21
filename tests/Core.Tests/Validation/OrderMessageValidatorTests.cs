using Core.Configuration;
using Core.Validation;

namespace Core.Tests.Validation;

public sealed class OrderMessageValidatorTests
{
    private static readonly CapacityConfiguration Configuration =
        CapacityConfigurationLoader.Load(FindRepositoryFile("data", "capacity-config.json"));

    [Fact]
    public void AggregateValidation_AllowsConfiguredButUnassignedCarrier()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                StoreId = "245",
                Carrier = "LASTMILE"
            }
        };

        var result = new OrderMessageValidator(Configuration).Validate(message);

        Assert.True(result.IsValid);
    }

    [Fact]
    public void AggregateValidation_ReportsAllDiscoveredErrors()
    {
        var message = new OrderMessage(
            " ",
            "Unknown",
            " ",
            0,
            new DateTimeOffset(2026, 11, 22, 10, 0, 0, TimeSpan.FromHours(-5)),
            new OrderPayload(
                "999",
                "UNKNOWN",
                new DateOnly(2026, 11, 23),
                new[] { new OrderItem("", 0), new OrderItem("SKU", -1) }));

        var result = new OrderMessageValidator(Configuration).Validate(message);

        Assert.False(result.IsValid);
        Assert.Contains("messageId: required", result.Details);
        Assert.Contains("orderId: required", result.Details);
        Assert.Contains("type: must be OrderCreated or OrderUpdated", result.Details);
        Assert.Contains("version: must be positive", result.Details);
        Assert.Contains("sentAt: must be a UTC instant", result.Details);
        Assert.Contains("payload.storeId: unknown configured store", result.Details);
        Assert.Contains("payload.carrier: unknown configured carrier", result.Details);
        Assert.Contains("payload.items.sku: required", result.Details);
        Assert.Contains("payload.items[SKU].qty: must be positive", result.Details);
    }

    [Fact]
    public void AggregateValidation_NormalizesRepeatedSkus()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                Items = new[]
                {
                    new OrderItem("SKU-A", 2),
                    new OrderItem("SKU-A", 3),
                    new OrderItem("SKU-B", 1)
                }
            }
        };

        var result = new OrderMessageValidator(Configuration).Validate(message);

        Assert.True(result.IsValid);
        Assert.Equal(
            new[] { new OrderItem("SKU-A", 5), new OrderItem("SKU-B", 1) },
            result.NormalizedMessage!.Payload.Items);
    }

    [Fact]
    public void AggregateValidation_RejectsUnknownCarrier()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with { Carrier = "UNKNOWN" }
        };

        var result = new OrderMessageValidator(Configuration).Validate(message);

        Assert.False(result.IsValid);
        Assert.Contains("payload.carrier: unknown configured carrier", result.Details);
    }

    [Fact]
    public void AggregateValidation_ReportsMissingShipDateAndSentAt()
    {
        var message = ValidMessage() with
        {
            SentAt = default,
            Payload = ValidMessage().Payload with
            {
                ShipDate = default
            }
        };

        var result = new OrderMessageValidator(Configuration).Validate(message);

        Assert.False(result.IsValid);
        Assert.Contains("payload.shipDate: required", result.Details);
        Assert.Contains("sentAt: required", result.Details);
    }

    private static OrderMessage ValidMessage()
    {
        return new OrderMessage(
            "m-1",
            "OrderCreated",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new OrderPayload(
                "101",
                "PARCEL",
                new DateOnly(2026, 11, 23),
                new[] { new OrderItem("SKU-1", 1) }));
    }

    private static string FindRepositoryFile(params string[] parts)
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            var candidate = Path.Combine(
                new[] { directory.FullName }.Concat(parts).ToArray());
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not locate repository fixture.");
    }
}

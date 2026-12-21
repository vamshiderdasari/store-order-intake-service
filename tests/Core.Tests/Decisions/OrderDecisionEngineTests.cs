using Core.Configuration;
using Core.Decisions;
using Core.Validation;

namespace Core.Tests.Decisions;

public sealed class OrderDecisionEngineTests
{
    private readonly CapacityConfiguration _configuration =
        CapacityConfigurationLoader.Load(FindRepositoryFile("data", "capacity-config.json"));

    [Fact]
    public void IndependentFailures_AggregateBothCapacityReasons()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                Items = new[] { new OrderItem("SKU", 2) }
            }
        };

        var decision = new OrderDecisionEngine(_configuration)
            .Evaluate(message, committedOrders: 3, committedItems: 11);

        Assert.False(decision.Accepted);
        Assert.Contains(OrderDecisionEngine.NoOrderCapacity, decision.ReasonCodes);
        Assert.Contains(OrderDecisionEngine.NoItemCapacity, decision.ReasonCodes);
    }

    [Fact]
    public void ShutOffSuppressesCapacityButKeepsCarrierAndCutoffFailures()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                StoreId = "245",
                ShipDate = new DateOnly(2026, 11, 24),
                Carrier = "PARCEL"
            },
            SentAt = new DateTimeOffset(2026, 11, 24, 17, 0, 1, TimeSpan.Zero)
        };

        var decision = new OrderDecisionEngine(_configuration)
            .Evaluate(message, 100, 100);

        Assert.False(decision.Accepted);
        Assert.Contains(OrderDecisionEngine.StoreShutOff, decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoOrderCapacity, decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoItemCapacity, decision.ReasonCodes);
        Assert.Contains(OrderDecisionEngine.PastCutoff, decision.ReasonCodes);
    }

    [Fact]
    public void ConfiguredButUnassignedCarrierReportsCarrierUnavailable()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                StoreId = "245",
                Carrier = "LASTMILE"
            }
        };

        var decision = new OrderDecisionEngine(_configuration)
            .Evaluate(message, 0, 0);

        Assert.Contains(OrderDecisionEngine.CarrierUnavailable, decision.ReasonCodes);
    }

    [Fact]
    public void BlackoutCarrierReportsCarrierUnavailable()
    {
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                ShipDate = new DateOnly(2026, 11, 26)
            }
        };

        var decision = new OrderDecisionEngine(_configuration)
            .Evaluate(message, 0, 0);

        Assert.Contains(OrderDecisionEngine.CarrierUnavailable, decision.ReasonCodes);
    }

    [Fact]
    public void ValidMessageIsAccepted()
    {
        var decision = new OrderDecisionEngine(_configuration)
            .Evaluate(ValidMessage(), 0, 0);

        Assert.True(decision.Accepted);
        Assert.Empty(decision.ReasonCodes);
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
                new[] { new OrderItem("SKU", 1) }));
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

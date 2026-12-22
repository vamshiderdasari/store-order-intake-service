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
    public void ShutOffAndPastCutoffAndBlackoutReportAllThreeReasonsWithoutCapacityReasons()
    {
        var date = new DateOnly(2026, 11, 26);
        var configuration = WithStore101ShutOff(date);
        var message = MessageForStore101(date, new DateTimeOffset(2026, 11, 26, 17, 0, 1, TimeSpan.Zero));

        var decision = new OrderDecisionEngine(configuration)
            .Evaluate(message, 100, 100);

        Assert.False(decision.Accepted);
        Assert.Equal(
            new[]
            {
                OrderDecisionEngine.StoreShutOff,
                OrderDecisionEngine.CarrierUnavailable,
                OrderDecisionEngine.PastCutoff
            },
            decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoOrderCapacity, decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoItemCapacity, decision.ReasonCodes);
    }

    [Fact]
    public void ShutOffAndPastCutoffReportBothReasonsWithoutCapacityReasons()
    {
        var date = new DateOnly(2026, 11, 23);
        var configuration = WithStore101ShutOff(date);
        var message = MessageForStore101(
            date,
            new DateTimeOffset(2026, 11, 23, 16, 0, 1, TimeSpan.Zero));

        var decision = new OrderDecisionEngine(configuration)
            .Evaluate(message, 100, 100);

        Assert.Equal(
            new[] { OrderDecisionEngine.StoreShutOff, OrderDecisionEngine.PastCutoff },
            decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoOrderCapacity, decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoItemCapacity, decision.ReasonCodes);
    }

    [Fact]
    public void ShutOffAndCarrierBlackoutReportBothReasonsWithoutCapacityReasons()
    {
        var date = new DateOnly(2026, 11, 26);
        var configuration = WithStore101ShutOff(date);
        var message = MessageForStore101(
            date,
            new DateTimeOffset(2026, 11, 26, 16, 0, 0, TimeSpan.Zero));

        var decision = new OrderDecisionEngine(configuration)
            .Evaluate(message, 100, 100);

        Assert.Equal(
            new[] { OrderDecisionEngine.StoreShutOff, OrderDecisionEngine.CarrierUnavailable },
            decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoOrderCapacity, decision.ReasonCodes);
        Assert.DoesNotContain(OrderDecisionEngine.NoItemCapacity, decision.ReasonCodes);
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

    private CapacityConfiguration WithStore101ShutOff(DateOnly date)
    {
        return _configuration with
        {
            Stores = _configuration.Stores
                .Select(store => store.StoreId == "101"
                    ? store with
                    {
                        ShutOffs = store.ShutOffs
                            .Append(new StoreShutOff(date, "Test shut-off"))
                            .ToArray()
                    }
                    : store)
                .ToArray()
        };
    }

    private static OrderMessage MessageForStore101(DateOnly date, DateTimeOffset sentAt)
    {
        var message = ValidMessage();
        return message with
        {
            Payload = message.Payload with { ShipDate = date },
            SentAt = sentAt
        };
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

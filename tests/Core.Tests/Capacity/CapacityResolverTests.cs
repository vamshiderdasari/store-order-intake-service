using Core.Configuration;
using Core.Capacity;

namespace Core.Tests.Capacity;

public class CapacityResolverTests
{
    [Fact]
    public void Shut_off_takes_precedence_over_override()
    {
        var configuration = CreateConfiguration();

        var result = CapacityResolver.Resolve(
            configuration,
            "101",
            new DateOnly(2026, 11, 24));

        Assert.NotNull(result);
        Assert.Equal("shut-off", result.Source);
        Assert.Equal(0, result.MaxOrders);
        Assert.Equal(0, result.MaxItems);
    }

    [Fact]
    public void Date_override_takes_precedence_over_base_schedule()
    {
        var configuration = CreateConfiguration();

        var result = CapacityResolver.Resolve(
            configuration,
            "101",
            new DateOnly(2026, 11, 27));

        Assert.NotNull(result);
        Assert.Equal("override", result.Source);
        Assert.Equal(5, result.MaxOrders);
        Assert.Equal(20, result.MaxItems);
    }

    [Fact]
    public void Latest_effective_base_schedule_is_used_with_weekday_capacity()
    {
        var configuration = CreateConfiguration();

        var result = CapacityResolver.Resolve(
            configuration,
            "245",
            new DateOnly(2026, 12, 1));

        Assert.NotNull(result);
        Assert.Equal("base", result.Source);
        Assert.Equal(4, result.MaxOrders);
        Assert.Equal(10, result.MaxItems);
    }

    [Fact]
    public void Zero_capacity_base_day_is_returned_as_base()
    {
        var configuration = CreateConfiguration();

        var result = CapacityResolver.Resolve(
            configuration,
            "101",
            new DateOnly(2026, 11, 29));

        Assert.NotNull(result);
        Assert.Equal("base", result.Source);
        Assert.Equal(0, result.MaxOrders);
        Assert.Equal(0, result.MaxItems);
    }

    [Fact]
    public void Unknown_store_returns_no_resolution()
    {
        var result = CapacityResolver.Resolve(
            CreateConfiguration(),
            "999",
            new DateOnly(2026, 11, 23));

        Assert.Null(result);
    }

    private static CapacityConfiguration CreateConfiguration()
    {
        var store101 = new StoreConfiguration(
            "101",
            "America/Detroit",
            ["PARCEL"],
            [
                new BaseSchedule(
                    new DateOnly(2026, 1, 5),
                    new Dictionary<DayOfWeek, DayCapacity>
                    {
                        [DayOfWeek.Monday] = new(3, 12),
                        [DayOfWeek.Sunday] = new(0, 0)
                    })
            ],
            [new CapacityOverride(new DateOnly(2026, 11, 27), 5, 20, "Black Friday")],
            [new StoreShutOff(new DateOnly(2026, 11, 24), "Ice storm")]);

        var store245 = new StoreConfiguration(
            "245",
            "America/Chicago",
            ["PARCEL"],
            [
                new BaseSchedule(
                    new DateOnly(2026, 1, 5),
                    new Dictionary<DayOfWeek, DayCapacity>
                    {
                        [DayOfWeek.Monday] = new(10, 40),
                        [DayOfWeek.Sunday] = new(0, 0)
                    }),
                new BaseSchedule(
                    new DateOnly(2026, 11, 30),
                    new Dictionary<DayOfWeek, DayCapacity>
                    {
                        [DayOfWeek.Monday] = new(4, 10),
                        [DayOfWeek.Tuesday] = new(4, 10)
                    })
            ],
            [],
            []);

        var carrier = new CarrierConfiguration(
            "PARCEL",
            new PickupWindow(new TimeOnly(12, 0), new TimeOnly(15, 0)),
            60,
            30,
            []);

        return new CapacityConfiguration([store101, store245], [carrier]);
    }
}

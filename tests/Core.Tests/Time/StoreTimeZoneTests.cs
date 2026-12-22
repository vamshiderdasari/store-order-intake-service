using Core.Time;

namespace Core.Tests.Time;

public class StoreTimeZoneTests
{
    [Fact]
    public void Configured_Detroit_zone_converts_EDT_wall_time_to_UTC()
    {
        var storeTime = new StoreTimeZone("America/Detroit");

        var utc = storeTime.ConvertWallTimeToUtc(
            new DateOnly(2026, 10, 30),
            new TimeOnly(12, 0));

        Assert.Equal(DateTimeOffset.Parse("2026-10-30T16:00:00Z"), utc);
    }

    [Fact]
    public void Configured_Detroit_zone_converts_EST_wall_time_to_UTC()
    {
        var storeTime = new StoreTimeZone("America/Detroit");

        var utc = storeTime.ConvertWallTimeToUtc(
            new DateOnly(2026, 11, 2),
            new TimeOnly(12, 0));

        Assert.Equal(DateTimeOffset.Parse("2026-11-02T17:00:00Z"), utc);
    }

    [Fact]
    public void UTC_instant_converts_back_to_configured_store_zone()
    {
        var storeTime = new StoreTimeZone("America/Detroit");
        var utc = DateTimeOffset.Parse("2026-11-02T17:00:00Z");

        var local = storeTime.ConvertUtcToLocal(utc);

        Assert.Equal(new DateTimeOffset(2026, 11, 2, 12, 0, 0, TimeSpan.FromHours(-5)), local);
    }
}

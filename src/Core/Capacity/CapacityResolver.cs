using Core.Configuration;

namespace Core.Capacity;

public static class CapacityResolver
{
    public static CapacityResolution? Resolve(
        CapacityConfiguration configuration,
        string storeId,
        DateOnly shipDate)
    {
        var store = configuration.Stores.FirstOrDefault(
            candidate => string.Equals(
                candidate.StoreId,
                storeId,
                StringComparison.Ordinal));

        if (store is null)
        {
            return null;
        }

        if (store.ShutOffs.Any(shutOff => shutOff.Date == shipDate))
        {
            return new CapacityResolution(storeId, shipDate, 0, 0, "shut-off");
        }

        var capacityOverride = store.Overrides
            .FirstOrDefault(candidate => candidate.Date == shipDate);

        if (capacityOverride is not null)
        {
            return new CapacityResolution(
                storeId,
                shipDate,
                capacityOverride.MaxOrders,
                capacityOverride.MaxItems,
                "override");
        }

        var schedule = store.BaseSchedules
            .Where(candidate => candidate.EffectiveFrom <= shipDate)
            .OrderByDescending(candidate => candidate.EffectiveFrom)
            .FirstOrDefault();

        if (schedule is null ||
            !schedule.Days.TryGetValue(shipDate.DayOfWeek, out var dayCapacity))
        {
            return new CapacityResolution(storeId, shipDate, 0, 0, "base");
        }

        return new CapacityResolution(
            storeId,
            shipDate,
            dayCapacity.MaxOrders,
            dayCapacity.MaxItems,
            "base");
    }
}

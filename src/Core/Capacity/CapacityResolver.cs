using Core.Configuration;

namespace Core.Capacity;

/// <summary>Resolves a store's applicable capacity rule for a ship date.</summary>
public static class CapacityResolver
{
    /// <summary>
    /// Applies shut-off, exact-date override, then the latest eligible base schedule.
    /// Returns null when the store is not configured.
    /// </summary>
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

        // Shut-offs override every other capacity source; exact-date overrides take
        // precedence over the latest base schedule effective on or before the date.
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

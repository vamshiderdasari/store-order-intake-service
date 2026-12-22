using System.Globalization;
using System.Text.Json;

namespace Core.Configuration;

/// <summary>Loads and validates the store and carrier configuration file.</summary>
public static class CapacityConfigurationLoader
{
    /// <summary>Reads configuration and rejects malformed data or invalid references.</summary>
    public static CapacityConfiguration Load(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new InvalidDataException("Configuration path is required.");
        }

        if (!File.Exists(path))
        {
            throw new InvalidDataException($"Configuration file does not exist: {path}");
        }

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            var stores = ReadStores(root);
            var carriers = ReadCarriers(root);

            if (stores.Count == 0)
            {
                throw new InvalidDataException("Configuration must contain at least one store.");
            }

            if (carriers.Count == 0)
            {
                throw new InvalidDataException("Configuration must contain at least one carrier.");
            }

            ValidateReferences(stores, carriers);
            return new CapacityConfiguration(stores, carriers);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Configuration contains invalid JSON.", exception);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new InvalidDataException("Configuration is malformed.", exception);
        }
    }

    private static IReadOnlyList<StoreConfiguration> ReadStores(JsonElement root)
    {
        var array = RequireArray(root, "stores");
        var stores = new List<StoreConfiguration>(array.GetArrayLength());

        foreach (var element in array.EnumerateArray())
        {
            var storeId = RequireString(element, "storeId");
            var timeZone = RequireString(element, "timeZone");

            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            }
            catch (TimeZoneNotFoundException exception)
            {
                throw new InvalidDataException($"Unknown IANA time zone '{timeZone}'.", exception);
            }

            var carriers = ReadStringList(element, "carriers");
            if (carriers.Count == 0)
            {
                throw new InvalidDataException($"Store '{storeId}' must assign at least one carrier.");
            }

            var baseSchedules = ReadBaseSchedules(RequireArray(element, "baseSchedules"));
            var overrides = ReadOverrides(RequireArray(element, "overrides"));
            var shutOffs = ReadShutOffs(RequireArray(element, "shutOffs"));
            stores.Add(new StoreConfiguration(storeId, timeZone, carriers, baseSchedules, overrides, shutOffs));
        }

        if (stores.Select(store => store.StoreId).Distinct(StringComparer.Ordinal).Count() != stores.Count)
        {
            throw new InvalidDataException("Store IDs must be unique.");
        }

        return stores;
    }

    private static IReadOnlyList<CarrierConfiguration> ReadCarriers(JsonElement root)
    {
        var array = RequireArray(root, "carriers");
        var carriers = new List<CarrierConfiguration>(array.GetArrayLength());

        foreach (var element in array.EnumerateArray())
        {
            var carrierCode = RequireString(element, "carrierCode");
            var pickupWindow = RequireObject(element, "pickupWindow");
            var start = ReadTime(pickupWindow, "start");
            var end = ReadTime(pickupWindow, "end");
            var fulfillmentBuffer = ReadNonNegativeInt(element, "fulfillmentBufferMinutes");
            var stagingBuffer = ReadNonNegativeInt(element, "stagingBufferMinutes");
            var blackoutDates = ReadDateList(element, "blackoutDates");

            carriers.Add(new CarrierConfiguration(
                carrierCode,
                new PickupWindow(start, end),
                fulfillmentBuffer,
                stagingBuffer,
                blackoutDates));
        }

        if (carriers.Select(carrier => carrier.CarrierCode).Distinct(StringComparer.Ordinal).Count() != carriers.Count)
        {
            throw new InvalidDataException("Carrier codes must be unique.");
        }

        return carriers;
    }

    private static IReadOnlyList<BaseSchedule> ReadBaseSchedules(JsonElement array)
    {
        var schedules = new List<BaseSchedule>(array.GetArrayLength());

        foreach (var element in array.EnumerateArray())
        {
            var effectiveFrom = ReadDate(element, "effectiveFrom");
            var days = RequireObject(element, "days");
            var capacities = new Dictionary<DayOfWeek, DayCapacity>();

            foreach (var dayProperty in days.EnumerateObject())
            {
                if (!TryParseDayOfWeek(dayProperty.Name, out var day))
                {
                    throw new InvalidDataException($"Unknown weekday '{dayProperty.Name}'.");
                }

                capacities.Add(day, new DayCapacity(
                    ReadNonNegativeInt(dayProperty.Value, "maxOrders"),
                    ReadNonNegativeInt(dayProperty.Value, "maxItems")));
            }

            schedules.Add(new BaseSchedule(effectiveFrom, capacities));
        }

        return schedules;
    }

    private static IReadOnlyList<CapacityOverride> ReadOverrides(JsonElement array)
    {
        var overrides = new List<CapacityOverride>(array.GetArrayLength());

        foreach (var element in array.EnumerateArray())
        {
            overrides.Add(new CapacityOverride(
                ReadDate(element, "date"),
                ReadNonNegativeInt(element, "maxOrders"),
                ReadNonNegativeInt(element, "maxItems"),
                RequireString(element, "reason")));
        }

        return overrides;
    }

    private static IReadOnlyList<StoreShutOff> ReadShutOffs(JsonElement array)
    {
        var shutOffs = new List<StoreShutOff>(array.GetArrayLength());

        foreach (var element in array.EnumerateArray())
        {
            shutOffs.Add(new StoreShutOff(
                ReadDate(element, "date"),
                RequireString(element, "reason")));
        }

        return shutOffs;
    }

    private static void ValidateReferences(
        IReadOnlyList<StoreConfiguration> stores,
        IReadOnlyList<CarrierConfiguration> carriers)
    {
        var carrierCodes = carriers
            .Select(carrier => carrier.CarrierCode)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var store in stores)
        {
            foreach (var carrierCode in store.Carriers)
            {
                if (!carrierCodes.Contains(carrierCode))
                {
                    throw new InvalidDataException(
                        $"Store '{store.StoreId}' references unknown carrier '{carrierCode}'.");
                }
            }
        }
    }

    private static IReadOnlyList<string> ReadStringList(JsonElement element, string propertyName)
    {
        var array = RequireArray(element, propertyName);
        var values = new List<string>(array.GetArrayLength());

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException($"Property '{propertyName}' must contain strings.");
            }

            var value = item.GetString();
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidDataException($"Property '{propertyName}' contains an empty value.");
            }

            values.Add(value);
        }

        return values;
    }

    private static IReadOnlyList<DateOnly> ReadDateList(JsonElement element, string propertyName)
    {
        var array = RequireArray(element, propertyName);
        var values = new List<DateOnly>(array.GetArrayLength());

        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException($"Property '{propertyName}' must contain dates.");
            }

            values.Add(ParseDate(item.GetString()!, propertyName));
        }

        return values;
    }

    private static JsonElement RequireArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException($"Property '{propertyName}' must be an array.");
        }

        return value;
    }

    private static JsonElement RequireObject(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException($"Property '{propertyName}' must be an object.");
        }

        return value;
    }

    private static string RequireString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.String)
        {
            throw new InvalidDataException($"Property '{propertyName}' must be a string.");
        }

        var text = value.GetString();
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidDataException($"Property '{propertyName}' cannot be empty.");
        }

        return text;
    }

    private static int ReadNonNegativeInt(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value) ||
            value.ValueKind != JsonValueKind.Number ||
            !value.TryGetInt32(out var number) ||
            number < 0)
        {
            throw new InvalidDataException(
                $"Property '{propertyName}' must be a non-negative integer.");
        }

        return number;
    }

    private static DateOnly ReadDate(JsonElement element, string propertyName)
    {
        return ParseDate(RequireString(element, propertyName), propertyName);
    }

    private static DateOnly ParseDate(string value, string propertyName)
    {
        if (!DateOnly.TryParseExact(
                value,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date))
        {
            throw new InvalidDataException(
                $"Property '{propertyName}' must be a valid yyyy-MM-dd date.");
        }

        return date;
    }

    private static TimeOnly ReadTime(JsonElement element, string propertyName)
    {
        var value = RequireString(element, propertyName);
        if (!TimeOnly.TryParseExact(
                value,
                "HH:mm",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var time))
        {
            throw new InvalidDataException(
                $"Property '{propertyName}' must be a valid HH:mm time.");
        }

        return time;
    }

    private static bool TryParseDayOfWeek(string value, out DayOfWeek day)
    {
        return Enum.TryParse(value, true, out day) &&
               Enum.IsDefined(day);
    }
}

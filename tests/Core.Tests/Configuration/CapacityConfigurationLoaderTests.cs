using Core.Configuration;

namespace Core.Tests.Configuration;

public class CapacityConfigurationLoaderTests
{
    [Fact]
    public void Valid_configuration_loads_stores_and_carriers()
    {
        var path = WriteConfiguration(
            """
            {
              "stores": [{
                "storeId": "101",
                "timeZone": "America/Detroit",
                "carriers": ["PARCEL"],
                "baseSchedules": [{
                  "effectiveFrom": "2026-01-05",
                  "days": {
                    "Monday": { "maxOrders": 3, "maxItems": 12 }
                  }
                }],
                "overrides": [],
                "shutOffs": []
              }],
              "carriers": [{
                "carrierCode": "PARCEL",
                "pickupWindow": { "start": "12:00", "end": "15:00" },
                "fulfillmentBufferMinutes": 60,
                "stagingBufferMinutes": 30,
                "blackoutDates": []
              }]
            }
            """);

        var configuration = CapacityConfigurationLoader.Load(path);

        Assert.Equal("101", Assert.Single(configuration.Stores).StoreId);
        Assert.Equal("PARCEL", Assert.Single(configuration.Carriers).CarrierCode);
    }

    [Fact]
    public void Missing_configuration_file_throws_invalid_data()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");

        var exception = Assert.Throws<InvalidDataException>(
            () => CapacityConfigurationLoader.Load(path));

        Assert.Contains("does not exist", exception.Message);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"stores":[],"carriers":[]}""")]
    [InlineData("""{"stores":"invalid","carriers":[]}""")]
    public void Malformed_configuration_throws_invalid_data(string json)
    {
        var path = WriteConfiguration(json);

        Assert.Throws<InvalidDataException>(
            () => CapacityConfigurationLoader.Load(path));
    }

    private static string WriteConfiguration(string json)
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".json");
        File.WriteAllText(path, json);
        return path;
    }
}

using System.Reflection;
using System.Text.Json;
using Core.Configuration;
using Core.Time;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Functions.Tests;

public sealed class GetStoreCapacityFunctionTests
{
    [Fact]
    public async Task KnownStoreReturnsCapacityLoadAndCarrierTimesOnExactRoute()
    {
        using var harness = CreateHarness();
        await harness.SeedStore101LoadAsync();

        var response = await harness.Function.Run(
            new DefaultHttpContext().Request,
            "101",
            "2026-11-23",
            CancellationToken.None);

        var result = Assert.IsType<OkObjectResult>(response);
        var json = JsonSerializer.SerializeToElement(
            result.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal("101", json.GetProperty("storeId").GetString());
        Assert.Equal("2026-11-23", json.GetProperty("date").GetString());
        Assert.Equal(3, json.GetProperty("capacity").GetProperty("maxOrders").GetInt32());
        Assert.Equal(12, json.GetProperty("capacity").GetProperty("maxItems").GetInt32());
        Assert.Equal("base", json.GetProperty("capacity").GetProperty("source").GetString());
        Assert.Equal(3, json.GetProperty("committed").GetProperty("orders").GetInt32());
        Assert.Equal(10, json.GetProperty("committed").GetProperty("items").GetInt32());
        Assert.Equal(0, json.GetProperty("remaining").GetProperty("orders").GetInt32());
        Assert.Equal(2, json.GetProperty("remaining").GetProperty("items").GetInt32());

        var carriers = json.GetProperty("carriers").EnumerateArray().ToArray();
        Assert.Equal(2, carriers.Length);
        var parcel = carriers.Single(
            carrier => carrier.GetProperty("carrierCode").GetString() == "PARCEL");
        Assert.Equal(
            "2026-11-23T11:00:00-05:00",
            parcel.GetProperty("cutoff").GetProperty("local").GetString());
        Assert.Equal(
            "America/Detroit",
            parcel.GetProperty("cutoff").GetProperty("timeZone").GetString());
        Assert.Equal(
            "2026-11-23T16:00:00Z",
            parcel.GetProperty("cutoff").GetProperty("utc").GetString());
        Assert.Equal(
            "2026-11-23T11:30:00-05:00",
            parcel.GetProperty("stagingDeadline").GetProperty("local").GetString());
        Assert.Equal(
            "2026-11-23T16:30:00Z",
            parcel.GetProperty("stagingDeadline").GetProperty("utc").GetString());
        Assert.False(parcel.GetProperty("blackedOut").GetBoolean());

        var lastMile = carriers.Single(
            carrier => carrier.GetProperty("carrierCode").GetString() == "LASTMILE");
        Assert.Equal(
            "2026-11-23T14:00:00-05:00",
            lastMile.GetProperty("cutoff").GetProperty("local").GetString());
        Assert.Equal(
            "2026-11-23T19:00:00Z",
            lastMile.GetProperty("cutoff").GetProperty("utc").GetString());
        Assert.Equal(
            "2026-11-23T15:30:00-05:00",
            lastMile.GetProperty("stagingDeadline").GetProperty("local").GetString());
        Assert.Equal(
            "2026-11-23T20:30:00Z",
            lastMile.GetProperty("stagingDeadline").GetProperty("utc").GetString());
        Assert.False(lastMile.GetProperty("blackedOut").GetBoolean());

        var method = typeof(GetStoreCapacityFunction).GetMethod(nameof(GetStoreCapacityFunction.Run))
            ?? throw new InvalidOperationException("GetStoreCapacity function method was not found.");
        var trigger = method.GetParameters()
            .SelectMany(parameter => parameter.GetCustomAttributes<HttpTriggerAttribute>())
            .Single();
        Assert.Equal("stores/{storeId}/capacity/{date}", trigger.Route);
        Assert.True(trigger.Methods?.Contains("get") ?? false);
    }

    [Fact]
    public async Task CarrierBlackoutIsReportedInCapacityResponse()
    {
        using var harness = CreateHarness();

        var response = Assert.IsType<OkObjectResult>(
            await harness.Function.Run(
                new DefaultHttpContext().Request,
                "101",
                "2026-11-26",
                CancellationToken.None));
        var json = JsonSerializer.SerializeToElement(
            response.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var parcel = json.GetProperty("carriers")
            .EnumerateArray()
            .Single(carrier => carrier.GetProperty("carrierCode").GetString() == "PARCEL");

        Assert.True(parcel.GetProperty("blackedOut").GetBoolean());
    }

    [Fact]
    public async Task Store101LocalTimesUseEdtOnOctober30()
    {
        using var harness = CreateHarness();

        var json = await GetCapacityJsonAsync(harness, "101", "2026-10-30");
        AssertCarrierTimes(
            FindCarrier(json, "PARCEL"),
            "2026-10-30T11:00:00-04:00",
            "2026-10-30T15:00:00Z",
            "2026-10-30T11:30:00-04:00",
            "2026-10-30T15:30:00Z");
        AssertCarrierTimes(
            FindCarrier(json, "LASTMILE"),
            "2026-10-30T14:00:00-04:00",
            "2026-10-30T18:00:00Z",
            "2026-10-30T15:30:00-04:00",
            "2026-10-30T19:30:00Z");
    }

    [Fact]
    public async Task Store245LocalTimesUseConfiguredChicagoZone()
    {
        using var harness = CreateHarness();

        var json = await GetCapacityJsonAsync(harness, "245", "2026-11-23");
        AssertCarrierTimes(
            FindCarrier(json, "PARCEL"),
            "2026-11-23T11:00:00-06:00",
            "2026-11-23T17:00:00Z",
            "2026-11-23T11:30:00-06:00",
            "2026-11-23T17:30:00Z");
    }

    [Fact]
    public async Task UnknownStoreReturnsNotFound()
    {
        using var harness = CreateHarness();

        var response = await harness.Function.Run(
            new DefaultHttpContext().Request,
            "999",
            "2026-11-23",
            CancellationToken.None);

        Assert.IsType<NotFoundResult>(response);
    }

    [Fact]
    public async Task InvalidCalendarDateReturnsBadRequest()
    {
        using var harness = CreateHarness();

        var response = await harness.Function.Run(
            new DefaultHttpContext().Request,
            "101",
            "2026-02-30",
            CancellationToken.None);

        Assert.IsType<BadRequestObjectResult>(response);
    }

    private static async Task<JsonElement> GetCapacityJsonAsync(
        Harness harness,
        string storeId,
        string date)
    {
        var response = Assert.IsType<OkObjectResult>(
            await harness.Function.Run(
                new DefaultHttpContext().Request,
                storeId,
                date,
                CancellationToken.None));
        return JsonSerializer.SerializeToElement(
            response.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private static JsonElement FindCarrier(JsonElement json, string carrierCode)
    {
        return json.GetProperty("carriers")
            .EnumerateArray()
            .Single(carrier => carrier.GetProperty("carrierCode").GetString() == carrierCode);
    }

    private static void AssertCarrierTimes(
        JsonElement carrier,
        string cutoffLocal,
        string cutoffUtc,
        string stagingLocal,
        string stagingUtc)
    {
        Assert.Equal(cutoffLocal, carrier.GetProperty("cutoff").GetProperty("local").GetString());
        Assert.Equal(cutoffUtc, carrier.GetProperty("cutoff").GetProperty("utc").GetString());
        Assert.Equal(
            stagingLocal,
            carrier.GetProperty("stagingDeadline").GetProperty("local").GetString());
        Assert.Equal(
            stagingUtc,
            carrier.GetProperty("stagingDeadline").GetProperty("utc").GetString());
    }

    private static Harness CreateHarness()
    {
        return new Harness();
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

    private sealed class Harness : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            $"store-order-intake-{Guid.NewGuid():N}");

        private readonly SqliteDatabase _database;
        private readonly CapacityConfiguration _configuration;

        public Harness()
        {
            Directory.CreateDirectory(_directory);
            _database = new SqliteDatabase(Path.Combine(_directory, "orders.db"));
            _database.Initialize();
            _configuration = CapacityConfigurationLoader.Load(
                FindRepositoryFile("data", "capacity-config.json"));
            Function = new GetStoreCapacityFunction(
                _configuration,
                _database,
                new CutoffCalculator());
        }

        public GetStoreCapacityFunction Function { get; }

        public async Task SeedStore101LoadAsync()
        {
            var service = new OrderProcessingService(
                _database,
                _configuration,
                new InMemoryEventPublisher());
            var quantities = new[] { 3, 2, 5 };
            for (var index = 0; index < quantities.Length; index++)
            {
                var message = new OrderMessage(
                    $"m-capacity-{index}",
                    "OrderCreated",
                    $"O-capacity-{index}",
                    1,
                    new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
                    new OrderPayload(
                        "101",
                        "PARCEL",
                        new DateOnly(2026, 11, 23),
                        [new OrderItem($"SKU-{index}", quantities[index])]));
                var result = await service.ProcessAsync(message);
                Assert.Equal("accepted", result.Status);
            }
        }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
    }
}

using System.Globalization;
using Core.Capacity;
using Core.Configuration;
using Core.Time;
using Infrastructure.Database;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;

namespace Functions;

/// <summary>
/// Adapts the capacity lookup to HTTP; the empty host route prefix keeps routes unprefixed.
/// </summary>
public sealed class GetStoreCapacityFunction(
    CapacityConfiguration configuration,
    SqliteDatabase database,
    CutoffCalculator cutoffCalculator)
{
    /// <summary>Returns resolved capacity, committed load, and configured carrier timing.</summary>
    [Function("GetStoreCapacity")]
    public async Task<IActionResult> Run(
        [HttpTrigger(
            AuthorizationLevel.Function,
            "get",
            Route = "stores/{storeId}/capacity/{date}")]
        HttpRequest request,
        string storeId,
        string date,
        CancellationToken cancellationToken)
    {
        if (!DateOnly.TryParseExact(
                date,
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var shipDate))
        {
            return new BadRequestObjectResult(new { error = "Date must use yyyy-MM-dd format." });
        }

        var store = configuration.Stores.FirstOrDefault(
            candidate => string.Equals(
                candidate.StoreId,
                storeId,
                StringComparison.Ordinal));
        var capacity = CapacityResolver.Resolve(configuration, storeId, shipDate);
        if (store is null || capacity is null)
        {
            return new NotFoundResult();
        }

        var committed = await ReadCommittedLoadAsync(
            storeId,
            shipDate,
            cancellationToken);
        var zone = new StoreTimeZone(store.TimeZone);
        var carriers = store.Carriers
            .Select(code => configuration.Carriers.Single(
                carrier => string.Equals(
                    carrier.CarrierCode,
                    code,
                    StringComparison.Ordinal)))
            .Select(carrier => CreateCarrierTiming(store, carrier, shipDate, zone))
            .ToArray();

        var response = new CapacityResponse(
            storeId,
            shipDate,
            new CapacityDetails(capacity.MaxOrders, capacity.MaxItems, capacity.Source),
            committed,
            new LoadDetails(
                capacity.MaxOrders - committed.Orders,
                capacity.MaxItems - committed.Items),
            carriers);
        return new OkObjectResult(response);
    }

    private async Task<LoadDetails> ReadCommittedLoadAsync(
        string storeId,
        DateOnly shipDate,
        CancellationToken cancellationToken)
    {
        using var connection = database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT orders, items
            FROM committed_load
            WHERE store_id = $storeId AND ship_date = $shipDate;
            """;
        command.Parameters.AddWithValue("$storeId", storeId);
        command.Parameters.AddWithValue("$shipDate", shipDate.ToString("yyyy-MM-dd"));

        using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new LoadDetails(reader.GetInt32(0), reader.GetInt32(1))
            : new LoadDetails(0, 0);
    }

    private CarrierTiming CreateCarrierTiming(
        StoreConfiguration store,
        CarrierConfiguration carrier,
        DateOnly shipDate,
        StoreTimeZone zone)
    {
        var cutoff = cutoffCalculator.CalculateCutoff(store, carrier, shipDate);
        var stagingDeadline = cutoffCalculator.CalculateStagingDeadline(
            store,
            carrier,
            shipDate);
        return new CarrierTiming(
            carrier.CarrierCode,
            CreateLocalUtcTime(cutoff, zone),
            CreateLocalUtcTime(stagingDeadline, zone),
            carrier.BlackoutDates.Contains(shipDate));
    }

    private static ScheduledTime CreateLocalUtcTime(
        DateTimeOffset utc,
        StoreTimeZone zone)
    {
        return new ScheduledTime(
            zone.ConvertUtcToLocal(utc).ToString(
                "yyyy-MM-dd'T'HH:mm:sszzz",
                CultureInfo.InvariantCulture),
            zone.TimeZoneId,
            utc.UtcDateTime.ToString(
                "yyyy-MM-dd'T'HH:mm:ss'Z'",
                CultureInfo.InvariantCulture));
    }

    private sealed record CapacityResponse(
        string StoreId,
        DateOnly Date,
        CapacityDetails Capacity,
        LoadDetails Committed,
        LoadDetails Remaining,
        IReadOnlyList<CarrierTiming> Carriers);

    private sealed record CapacityDetails(int MaxOrders, int MaxItems, string Source);

    private sealed record LoadDetails(int Orders, int Items);

    private sealed record CarrierTiming(
        string CarrierCode,
        ScheduledTime Cutoff,
        ScheduledTime StagingDeadline,
        bool BlackedOut);

    private sealed record ScheduledTime(
        string Local,
        string TimeZone,
        string Utc);
}

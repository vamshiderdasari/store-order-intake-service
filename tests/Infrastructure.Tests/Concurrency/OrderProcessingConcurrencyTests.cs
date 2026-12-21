using System.Text.Json;
using Core.Configuration;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;

namespace Infrastructure.Tests.Concurrency;

public sealed class OrderProcessingConcurrencyTests
{
    [Fact]
    public async Task SameBucketBurstWithRetriesDoesNotOverbookOrDoubleCount()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var messages = Enumerable.Range(1, 32)
                .Select(index => Message(
                    $"m-{index:D2}",
                    $"O-{index:D2}",
                    1,
                    1))
                .ToArray();
            var deliveries = messages
                .Select(message => service.ProcessAsync(message))
                .Concat(messages.Where((_, index) => index % 4 == 0)
                    .Select(message => service.ProcessAsync(message)))
                .ToArray();
            var results = await Task.WhenAll(deliveries);

            Assert.Equal(40, results.Length);
            Assert.Equal(8, results.Count(result => result.Status == "duplicate"));
            Assert.Equal(32, ReadScalar(database, "SELECT COUNT(*) FROM processed_messages;"));
            Assert.Equal(32, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(32, ReadScalar(database, "SELECT COUNT(*) FROM outbox;"));
            Assert.Equal(32, publisher.PublishedEvents.Count);
            Assert.Equal(
                32,
                publisher.PublishedEvents.Select(decision => decision.EventId).Distinct().Count());

            var committed = ReadCommittedLoad(
                database,
                "101",
                new DateOnly(2026, 11, 23));
            var accepted = ReadAcceptedTotals(
                database,
                "101",
                new DateOnly(2026, 11, 23));
            Assert.Equal(accepted, committed);
            Assert.InRange(committed.Orders, 0, 3);
            Assert.InRange(committed.Items, 0, 12);
            Assert.Equal(3, committed.Orders);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task ConcurrentHigherVersionsLeaveOnlyHighestAcceptedVersionInLoad()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            await service.ProcessAsync(Message("m-v1", "O-versioned", 1, 1));

            var lower = Message("m-v2", "O-versioned", 2, 2);
            var higher = Message("m-v3", "O-versioned", 3, 3);
            var results = await Task.WhenAll(
                service.ProcessAsync(lower),
                service.ProcessAsync(higher));

            Assert.Equal(3, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(3, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(3, ReadScalar(database, "SELECT items FROM committed_load;"));
            Assert.Contains(results, result => result.Status == "accepted");
            Assert.All(results, result => Assert.Contains(result.Status, new[] { "accepted", "stale" }));
            Assert.Equal(results.Count(result => result.Status == "accepted") + 1,
                publisher.PublishedEvents.Count);
            Assert.Equal(
                (1, 3),
                ReadAcceptedTotals(database, "101", new DateOnly(2026, 11, 23)));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    private static (SqliteDatabase Database, OrderProcessingService Service,
        InMemoryEventPublisher Publisher, string Path) CreateService()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(path);
        database.Initialize();
        var root = FindRepositoryRoot();
        var configuration = CapacityConfigurationLoader.Load(
            Path.Combine(root, "data", "capacity-config.json"));
        var publisher = new InMemoryEventPublisher();
        return (
            database,
            new OrderProcessingService(database, configuration, publisher),
            publisher,
            path);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "data", "capacity-config.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new FileNotFoundException("Could not locate capacity configuration.");
    }

    private static OrderMessage Message(
        string messageId,
        string orderId,
        int version,
        int quantity)
    {
        return new OrderMessage(
            messageId,
            version == 1 ? "OrderCreated" : "OrderUpdated",
            orderId,
            version,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new OrderPayload(
                "101",
                "PARCEL",
                new DateOnly(2026, 11, 23),
                new[] { new OrderItem("SKU", quantity) }));
    }

    private static (int Orders, int Items) ReadCommittedLoad(
        SqliteDatabase database,
        string storeId,
        DateOnly shipDate)
    {
        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT orders, items
            FROM committed_load
            WHERE store_id = $storeId AND ship_date = $shipDate;
            """;
        command.Parameters.AddWithValue("$storeId", storeId);
        command.Parameters.AddWithValue("$shipDate", shipDate.ToString("yyyy-MM-dd"));
        using var reader = command.ExecuteReader();
        return reader.Read() ? (reader.GetInt32(0), reader.GetInt32(1)) : (0, 0);
    }

    private static (int Orders, int Items) ReadAcceptedTotals(
        SqliteDatabase database,
        string storeId,
        DateOnly shipDate)
    {
        var orders = 0;
        var items = 0;
        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT accepted_payload FROM orders WHERE accepted_payload IS NOT NULL;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var payload = JsonSerializer.Deserialize<OrderPayload>(reader.GetString(0))
                ?? throw new InvalidOperationException("Expected an accepted order payload.");
            if (payload.StoreId == storeId && payload.ShipDate == shipDate)
            {
                orders++;
                items += payload.Items.Sum(item => item.Qty);
            }
        }

        return (orders, items);
    }

    private static int ReadScalar(SqliteDatabase database, string sql)
    {
        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static void DeleteDatabase(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

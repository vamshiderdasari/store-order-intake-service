using System.Text.Json;
using Core.Configuration;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Processing;

public sealed class OrderMoveTests
{
    [Fact]
    public async Task AcceptedStoreMoveAtomicallyReleasesOldBucketAndReservesNewBucket()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(Message(
                "m-v1",
                "O-move",
                1,
                "101",
                new DateOnly(2026, 11, 23),
                4));
            var moved = await service.ProcessAsync(Message(
                "m-v2",
                "O-move",
                2,
                "245",
                new DateOnly(2026, 11, 23),
                6));

            Assert.Equal("accepted", moved.Status);
            AssertBucket(database, "101", new DateOnly(2026, 11, 23), 0, 0);
            AssertBucket(database, "245", new DateOnly(2026, 11, 23), 1, 6);
            AssertLoadMatchesAcceptedOrders(database);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task AcceptedDateMoveAtomicallyReleasesOldBucketAndReservesNewBucket()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(Message(
                "m-v1",
                "O-move",
                1,
                "101",
                new DateOnly(2026, 11, 23),
                3));
            var moved = await service.ProcessAsync(Message(
                "m-v2",
                "O-move",
                2,
                "101",
                new DateOnly(2026, 11, 24),
                5));

            Assert.Equal("accepted", moved.Status);
            AssertBucket(database, "101", new DateOnly(2026, 11, 23), 0, 0);
            AssertBucket(database, "101", new DateOnly(2026, 11, 24), 1, 5);
            AssertLoadMatchesAcceptedOrders(database);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task RejectedMoveLeavesBothBucketsAndAcceptedOrderUnchanged()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(Message(
                "m-v1",
                "O-move",
                1,
                "101",
                new DateOnly(2026, 11, 23),
                3));
            var rejectedMove = await service.ProcessAsync(Message(
                "m-v2",
                "O-move",
                2,
                "245",
                new DateOnly(2026, 11, 24),
                2));

            Assert.Equal("rejected", rejectedMove.Status);
            Assert.Contains("STORE_SHUT_OFF", rejectedMove.Decision!.ReasonCodes);
            AssertBucket(database, "101", new DateOnly(2026, 11, 23), 1, 3);
            Assert.Equal(
                0,
                ReadScalar(
                    database,
                    "SELECT COUNT(*) FROM committed_load WHERE store_id = '245' AND ship_date = '2026-11-24';"));
            Assert.Equal(2, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Contains(
                "\"StoreId\":\"101\"",
                ReadText(database, "SELECT accepted_payload FROM orders;"));
            AssertLoadMatchesAcceptedOrders(database);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    private static (SqliteDatabase Database, OrderProcessingService Service, string Path)
        CreateService()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(path);
        database.Initialize();
        var root = FindRepositoryRoot();
        var configuration = CapacityConfigurationLoader.Load(
            Path.Combine(root, "data", "capacity-config.json"));
        return (
            database,
            new OrderProcessingService(
                database,
                configuration,
                new InMemoryEventPublisher()),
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
        string storeId,
        DateOnly shipDate,
        int quantity)
    {
        return new OrderMessage(
            messageId,
            "OrderUpdated",
            orderId,
            version,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new OrderPayload(
                storeId,
                "PARCEL",
                shipDate,
                new[] { new OrderItem("SKU", quantity) }));
    }

    private static void AssertBucket(
        SqliteDatabase database,
        string storeId,
        DateOnly shipDate,
        int expectedOrders,
        int expectedItems)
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
        Assert.True(reader.Read());
        Assert.Equal(expectedOrders, reader.GetInt32(0));
        Assert.Equal(expectedItems, reader.GetInt32(1));
    }

    private static void AssertLoadMatchesAcceptedOrders(SqliteDatabase database)
    {
        var expected = new Dictionary<(string StoreId, string ShipDate), (int Orders, int Items)>();
        using (var connection = database.CreateConnection())
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT accepted_payload FROM orders WHERE accepted_payload IS NOT NULL;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var payload = JsonSerializer.Deserialize<OrderPayload>(reader.GetString(0))
                    ?? throw new InvalidOperationException("Expected an accepted payload.");
                var key = (payload.StoreId, payload.ShipDate.ToString("yyyy-MM-dd"));
                var current = expected.GetValueOrDefault(key);
                expected[key] = (current.Orders + 1, current.Items + payload.Items.Sum(item => item.Qty));
            }
        }

        var actual = new Dictionary<(string StoreId, string ShipDate), (int Orders, int Items)>();
        using (var connection = database.CreateConnection())
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                "SELECT store_id, ship_date, orders, items FROM committed_load;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                actual[(reader.GetString(0), reader.GetString(1))] =
                    (reader.GetInt32(2), reader.GetInt32(3));
            }
        }

        var nonEmptyActual = actual
            .Where(entry => entry.Value.Orders != 0 || entry.Value.Items != 0)
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        Assert.Equal(expected, nonEmptyActual);
    }

    private static int ReadScalar(SqliteDatabase database, string sql)
    {
        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string ReadText(SqliteDatabase database, string sql)
    {
        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar())
            ?? throw new InvalidOperationException("Expected a text value from the database.");
    }

    private static void DeleteDatabase(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

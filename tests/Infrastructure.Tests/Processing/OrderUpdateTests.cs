using Core.Configuration;
using Core.Events;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Processing;

public sealed class OrderUpdateTests
{
    [Fact]
    public async Task UnseenOrderUpdatedMessageIsProcessedAsCreateAtItsVersion()
    {
        var (database, service, path) = CreateService();
        try
        {
            var result = await service.ProcessAsync(
                ValidMessage("m-update", "O-update", 7, 2));

            Assert.Equal("accepted", result.Status);
            Assert.Equal(7, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(7, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(2, ReadScalar(database, "SELECT items FROM committed_load;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task AcceptedSameBucketReplacementReleasesOldLoadBeforeCapacityCheck()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(ValidMessage("m-v1", "O-update", 1, 8));
            var replacement = await service.ProcessAsync(
                ValidMessage("m-v2", "O-update", 2, 12));

            Assert.Equal("accepted", replacement.Status);
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(12, ReadScalar(database, "SELECT items FROM committed_load;"));
            Assert.Equal(2, ReadScalar(database, "SELECT accepted_version FROM orders;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task RejectedReplacementPreservesAcceptedOrderAndItsLoad()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(ValidMessage("m-v1", "O-update", 1, 2));
            var replacement = await service.ProcessAsync(
                ValidMessage("m-v2", "O-update", 2, 13));

            Assert.Equal("rejected", replacement.Status);
            Assert.Contains("NO_ITEM_CAPACITY", replacement.Decision!.ReasonCodes);
            Assert.Equal(2, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(2, ReadScalar(database, "SELECT items FROM committed_load;"));
            Assert.Contains("\"Qty\":2", ReadText(database, "SELECT accepted_payload FROM orders;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task HigherOrderCreatedVersionFollowsUpdateVersionRules()
    {
        var (database, service, path) = CreateService();
        try
        {
            await service.ProcessAsync(
                ValidMessage("m-created-v1", "O-created", 1, 2, "OrderCreated"));
            var result = await service.ProcessAsync(
                ValidMessage("m-created-v2", "O-created", 2, 3, "OrderCreated"));

            Assert.Equal("accepted", result.Status);
            Assert.Equal(2, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(2, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(3, ReadScalar(database, "SELECT items FROM committed_load;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task HigherVersionCanRecoverAfterEarlierBusinessRejection()
    {
        var (database, service, path) = CreateService();
        try
        {
            var rejected = await service.ProcessAsync(
                ValidMessage("m-v1-rejected", "O-recover", 1) with
                {
                    SentAt = new DateTimeOffset(2026, 11, 23, 18, 0, 1, TimeSpan.Zero)
                });
            var recovered = await service.ProcessAsync(
                ValidMessage("m-v2", "O-recover", 2));

            Assert.Equal("rejected", rejected.Status);
            Assert.Equal("accepted", recovered.Status);
            Assert.Equal(2, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(2, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT items FROM committed_load;"));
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

    private static OrderMessage ValidMessage(
        string messageId,
        string orderId,
        int version,
        int quantity = 1,
        string type = "OrderUpdated")
    {
        return new OrderMessage(
            messageId,
            type,
            orderId,
            version,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new OrderPayload(
                "101",
                "PARCEL",
                new DateOnly(2026, 11, 23),
                new[] { new OrderItem("SKU", quantity) }));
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

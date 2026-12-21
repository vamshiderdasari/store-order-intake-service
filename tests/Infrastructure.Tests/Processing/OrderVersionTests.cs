using Core.Configuration;
using Core.Events;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Processing;

public sealed class OrderVersionTests
{
    [Fact]
    public async Task EqualAndLowerVersionsAreIgnoredWithoutChangingAcceptedLoad()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var accepted = await service.ProcessAsync(ValidMessage("m-v3", "O-v", 3));
            var equal = await service.ProcessAsync(ValidMessage("m-v3-equal", "O-v", 3, 5));
            var lower = await service.ProcessAsync(ValidMessage("m-v2", "O-v", 2, 5));

            Assert.Equal("accepted", accepted.Status);
            Assert.Equal("stale", equal.Status);
            Assert.Null(equal.Decision);
            Assert.Equal("stale", lower.Status);
            Assert.Null(lower.Decision);
            Assert.Single(publisher.PublishedEvents);
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT items FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task BusinessRejectedVersionAdvancesWatermark()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            await service.ProcessAsync(ValidMessage("m-v1", "O-v", 1));
            var rejected = await service.ProcessAsync(
                ValidMessage("m-v2-rejected", "O-v", 2) with
                {
                    SentAt = new DateTimeOffset(2026, 11, 23, 18, 0, 1, TimeSpan.Zero)
                });
            var stale = await service.ProcessAsync(
                ValidMessage("m-v2-retry", "O-v", 2));

            Assert.Equal("rejected", rejected.Status);
            Assert.Equal("stale", stale.Status);
            Assert.Null(stale.Decision);
            Assert.Equal(2, publisher.PublishedEvents.Count);
            Assert.Equal(2, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT items FROM committed_load;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task InvalidMessageDoesNotAdvanceVersionWatermark()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var invalid = ValidMessage("m-invalid-v4", "O-v", 4) with
            {
                Payload = new OrderPayload(
                    "unknown-store",
                    "PARCEL",
                    new DateOnly(2026, 11, 23),
                    new[] { new OrderItem("SKU", 1) })
            };

            var invalidResult = await service.ProcessAsync(invalid);
            var valid = await service.ProcessAsync(ValidMessage("m-valid-v1", "O-v", 1));

            Assert.Equal("rejected", invalidResult.Status);
            Assert.Equal("accepted", valid.Status);
            Assert.Equal(1, ReadScalar(database, "SELECT latest_processed_version FROM orders;"));
            Assert.Equal(1, ReadScalar(database, "SELECT accepted_version FROM orders;"));
            Assert.Equal(2, publisher.PublishedEvents.Count);
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task RepeatedStaleMessageProducesNoDecisionOrEvent()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            await service.ProcessAsync(ValidMessage("m-v2", "O-v", 2));
            var stale = ValidMessage("m-v1", "O-v", 1);

            var first = await service.ProcessAsync(stale);
            var second = await service.ProcessAsync(stale);

            Assert.Equal("stale", first.Status);
            Assert.Null(first.Decision);
            Assert.Equal("stale", second.Status);
            Assert.Null(second.Decision);
            Assert.Single(publisher.PublishedEvents);
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM processed_messages;"));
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

    private static OrderMessage ValidMessage(
        string messageId,
        string orderId,
        int version,
        int quantity = 1)
    {
        return new OrderMessage(
            messageId,
            "OrderUpdated",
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

    private static void DeleteDatabase(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}

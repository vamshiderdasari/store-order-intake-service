using Core.Configuration;
using Core.Events;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Processing;

public sealed class DuplicateMessageTests
{
    [Fact]
    public async Task AcceptedDuplicateReturnsOriginalDecisionWithoutRecountOrSecondEvent()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var message = ValidMessage("m-accepted", "O-accepted");

            var original = await service.ProcessAsync(message);
            var duplicate = await service.ProcessAsync(message);

            AssertDuplicateReturnsOriginal(original, duplicate);
            Assert.Single(publisher.PublishedEvents);
            Assert.Equal(1, ReadScalar(database, "SELECT orders FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT items FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM outbox;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task RejectedDuplicateReturnsOriginalDecisionWithoutSecondEvent()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var message = ValidMessage("m-rejected", "O-rejected") with
            {
                SentAt = new DateTimeOffset(2026, 11, 23, 18, 0, 1, TimeSpan.Zero)
            };

            var original = await service.ProcessAsync(message);
            var duplicate = await service.ProcessAsync(message);

            AssertDuplicateReturnsOriginal(original, duplicate);
            Assert.Equal("rejected", original.Decision!.Outcome);
            Assert.Single(publisher.PublishedEvents);
            Assert.Equal(0, ReadScalar(database, "SELECT COUNT(*) FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM outbox;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    [Fact]
    public async Task InvalidDuplicateReturnsOriginalDecisionWithoutSecondEvent()
    {
        var (database, service, publisher, path) = CreateService();
        try
        {
            var message = ValidMessage("m-invalid", "O-invalid") with
            {
                Payload = new OrderPayload(
                    "unknown-store",
                    "PARCEL",
                    new DateOnly(2026, 11, 23),
                    new[] { new OrderItem("SKU", 0) })
            };

            var original = await service.ProcessAsync(message);
            var duplicate = await service.ProcessAsync(message);

            AssertDuplicateReturnsOriginal(original, duplicate);
            Assert.Contains("INVALID_MESSAGE", original.Decision!.ReasonCodes);
            Assert.Single(publisher.PublishedEvents);
            Assert.Equal(0, ReadScalar(database, "SELECT COUNT(*) FROM committed_load;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(1, ReadScalar(database, "SELECT COUNT(*) FROM outbox;"));
        }
        finally
        {
            DeleteDatabase(path);
        }
    }

    private static void AssertDuplicateReturnsOriginal(
        ProcessingResult original,
        ProcessingResult duplicate)
    {
        Assert.Equal("duplicate", duplicate.Status);
        Assert.NotNull(original.Decision);
        Assert.NotNull(duplicate.Decision);
        Assert.Equal(original.Decision.Serialize(), duplicate.Decision.Serialize());
    }

    private static (SqliteDatabase Database, OrderProcessingService Service,
        InMemoryEventPublisher Publisher, string Path) CreateService()
    {
        var path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(path);
        database.Initialize();

        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null &&
               !File.Exists(System.IO.Path.Combine(
                   directory.FullName, "data", "capacity-config.json")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new FileNotFoundException("Could not locate capacity configuration.");
        }

        var configuration = CapacityConfigurationLoader.Load(
            System.IO.Path.Combine(directory.FullName, "data", "capacity-config.json"));
        var publisher = new InMemoryEventPublisher();
        var service = new OrderProcessingService(database, configuration, publisher);
        return (database, service, publisher, path);
    }

    private static OrderMessage ValidMessage(string messageId, string orderId)
    {
        return new OrderMessage(
            messageId,
            "OrderCreated",
            orderId,
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new OrderPayload(
                "101",
                "PARCEL",
                new DateOnly(2026, 11, 23),
                new[] { new OrderItem("SKU", 1) }));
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

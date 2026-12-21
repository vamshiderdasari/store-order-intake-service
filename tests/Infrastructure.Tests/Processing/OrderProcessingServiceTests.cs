using Core.Configuration;
using Core.Events;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Processing;

public sealed class OrderProcessingServiceTests
{
    [Fact]
    public async Task AcceptedMessageReservesLoadAndPersistsDecision()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var service = CreateService(database, publisher);
        var message = ValidMessage();

        var result = await service.ProcessAsync(message);

        Assert.Equal("accepted", result.Status);
        Assert.NotNull(result.Decision);
        Assert.Single(publisher.PublishedEvents);

        using var connection = database.CreateConnection();
        connection.Open();
        Assert.Equal(1, Scalar(connection, "SELECT COUNT(*) FROM processed_messages;"));
        Assert.Equal(1, Scalar(connection, "SELECT orders FROM committed_load WHERE store_id = '101' AND ship_date = '2026-11-23';"));
        Assert.Equal(1, Scalar(connection, "SELECT items FROM committed_load WHERE store_id = '101' AND ship_date = '2026-11-23';"));
    }

    [Fact]
    public async Task RejectedMessageHasDecisionWithoutLoadChange()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var service = CreateService(database, publisher);
        var message = ValidMessage() with
        {
            SentAt = new DateTimeOffset(2026, 11, 23, 17, 0, 1, TimeSpan.Zero)
        };

        var result = await service.ProcessAsync(message);

        Assert.Equal("rejected", result.Status);
        Assert.Contains("PAST_CUTOFF", result.Decision!.ReasonCodes);
        Assert.Single(publisher.PublishedEvents);

        using var connection = database.CreateConnection();
        connection.Open();
        Assert.Equal(0, Scalar(connection,
            "SELECT COUNT(*) FROM committed_load WHERE store_id = '101' AND ship_date = '2026-11-23';"));
    }

    [Fact]
    public async Task CorrelatableInvalidMessageSavesDecisionAndLogsDetailsWithoutLoad()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var logger = new RecordingLogger();
        var deadLetter = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dead");
        var service = CreateService(database, publisher, logger, deadLetter);
        var message = ValidMessage() with
        {
            Payload = ValidMessage().Payload with
            {
                StoreId = "999",
                Items = new[] { new Core.Validation.OrderItem("SKU", 0) }
            }
        };

        var result = await service.ProcessAsync(message);

        Assert.Equal("rejected", result.Status);
        Assert.Contains("INVALID_MESSAGE", result.Decision!.ReasonCodes);
        Assert.Contains("payload.storeId: unknown configured store", result.Decision.ValidationDetails);
        Assert.Contains("payload.items[SKU].qty: must be positive", result.Decision.ValidationDetails);
        Assert.Single(logger.Messages);
        Assert.DoesNotContain("uncorrelatable", logger.Messages[0], StringComparison.OrdinalIgnoreCase);

        using var connection = database.CreateConnection();
        connection.Open();
        Assert.Equal(0, Scalar(connection, "SELECT COUNT(*) FROM committed_load;"));
        Assert.Equal(1, Scalar(connection, "SELECT COUNT(*) FROM processed_messages;"));
    }

    [Fact]
    public async Task DuplicateMessageReturnsOriginalDecisionWithoutSecondEvent()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var service = CreateService(database, publisher);
        var message = ValidMessage();

        var first = await service.ProcessAsync(message);
        var duplicate = await service.ProcessAsync(message);

        Assert.Equal("duplicate", duplicate.Status);
        Assert.Equal(first.Decision!.DecisionId, duplicate.Decision!.DecisionId);
        Assert.Single(publisher.PublishedEvents);
    }

    [Fact]
    public async Task UnreadableInputIsDeadLetteredAndLoggedWithoutEvent()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var logger = new RecordingLogger();
        var deadLetter = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dead");
        var service = CreateService(database, publisher, logger, deadLetter);

        var results = await service.ProcessAsync("{");

        Assert.Equal("dead-letter", Assert.Single(results).Status);
        Assert.Empty(publisher.PublishedEvents);
        Assert.Single(logger.Messages);
        Assert.True(File.Exists(deadLetter));
    }

    [Fact]
    public async Task BadDateAndQuantitySaveCorrelatableInvalidDecisionAndOutbox()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var service = CreateService(database, publisher);
        var json =
            """
            {
              "messageId": "m-bad",
              "orderId": "O-bad",
              "type": "OrderCreated",
              "version": 1,
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "bad-date",
                "items": [{ "sku": "SKU-1", "qty": "many" }]
              }
            }
            """;

        var result = await service.ProcessAsync(json);

        var processing = Assert.Single(result);
        Assert.Equal("rejected", processing.Status);
        Assert.Equal("OrderRejected", processing.Decision!.EventType);
        Assert.Contains("INVALID_MESSAGE", processing.Decision.ReasonCodes);
        Assert.Single(publisher.PublishedEvents);

        using var connection = database.CreateConnection();
        connection.Open();
        Assert.Equal(1, Scalar(connection,
            "SELECT COUNT(*) FROM processed_messages WHERE message_id = 'm-bad';"));
        Assert.Equal(1, Scalar(connection,
            "SELECT COUNT(*) FROM decisions WHERE message_id = 'm-bad';"));
        Assert.Equal(1, Scalar(connection,
            "SELECT COUNT(*) FROM outbox WHERE event_type = 'OrderRejected';"));
        Assert.Equal(0, Scalar(connection, "SELECT COUNT(*) FROM committed_load;"));
    }

    [Fact]
    public async Task DatabaseFailureRollsBackEveryMessageWrite()
    {
        var database = CreateDatabase();
        using (var connection = database.CreateConnection())
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DROP TABLE decisions;";
            command.ExecuteNonQuery();
        }

        var service = CreateService(database, new InMemoryEventPublisher());

        await Assert.ThrowsAsync<SqliteException>(
            () => service.ProcessAsync(ValidMessage()));

        using var verification = database.CreateConnection();
        verification.Open();
        Assert.Equal(0, Scalar(verification, "SELECT COUNT(*) FROM committed_load;"));
        Assert.Equal(0, Scalar(verification, "SELECT COUNT(*) FROM processed_messages;"));
        Assert.Equal(0, Scalar(verification,
            "SELECT COUNT(*) FROM orders WHERE order_id = 'O-1';"));
    }

    private static SqliteDatabase CreateDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(path);
        database.Initialize();
        return database;
    }

    private static OrderProcessingService CreateService(
        SqliteDatabase database,
        IEventPublisher publisher,
        IOrderProcessingLogger? logger = null,
        string? deadLetterPath = null)
    {
        var configuration = CapacityConfigurationLoader.Load(
            FindRepositoryFile("data", "capacity-config.json"));
        return new OrderProcessingService(
            database,
            configuration,
            publisher,
            deadLetterPath,
            logger);
    }

    private static Core.Validation.OrderMessage ValidMessage()
    {
        return new Core.Validation.OrderMessage(
            "m-1",
            "OrderCreated",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero),
            new Core.Validation.OrderPayload(
                "101",
                "PARCEL",
                new DateOnly(2026, 11, 23),
                new[] { new Core.Validation.OrderItem("SKU", 1) }));
    }

    private static int Scalar(SqliteConnection connection, string sql)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(command.ExecuteScalar());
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

    private sealed class RecordingLogger : IOrderProcessingLogger
    {
        public List<string> Messages { get; } = new();

        public void Log(string message)
        {
            Messages.Add(message);
        }
    }
}

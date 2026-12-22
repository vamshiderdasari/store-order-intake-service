using Core.Events;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Outbox;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Outbox;

public sealed class OutboxDispatcherTests
{
    [Fact]
    public async Task PendingEventIsPublishedAndAcknowledged()
    {
        var database = CreateDatabase();
        var publisher = new InMemoryEventPublisher();
        var eventItem = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        InsertDecisionAndOutbox(database, eventItem);

        await new OutboxDispatcher(database, publisher).DrainAsync();

        Assert.Single(publisher.PublishedEvents);
        using var connection = database.CreateConnection();
        connection.Open();
        Assert.Equal("delivered", new OutboxRepository()
            .GetPending(connection)
            .Count == 0
            ? "delivered"
            : "pending");
    }

    [Fact]
    public async Task PendingRetryRemainsPendingAndRecordsAttempt()
    {
        var database = CreateDatabase();
        var failingPublisher = new FailingPublisher();
        var eventItem = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        InsertDecisionAndOutbox(database, eventItem);

        await new OutboxDispatcher(database, failingPublisher).DrainAsync();

        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT delivery_status, attempts, last_error FROM outbox;";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal("pending", reader.GetString(0));
        Assert.Equal(1, reader.GetInt32(1));
        Assert.False(string.IsNullOrWhiteSpace(reader.GetString(2)));
    }

    [Fact]
    public async Task DeliveryAcknowledgementMarksOneRowDelivered()
    {
        var database = CreateDatabase();
        var eventItem = DecisionEvent.Accepted(
            "m-1",
            "O-1",
            1,
            new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

        InsertDecisionAndOutbox(database, eventItem);

        await new OutboxDispatcher(database, new InMemoryEventPublisher()).DrainAsync();

        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT COUNT(*) FROM outbox WHERE delivery_status = 'delivered';";
        Assert.Equal(1, Convert.ToInt32(command.ExecuteScalar()));
    }

    private static SqliteDatabase CreateDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(path);
        database.Initialize();
        return database;
    }

    private static void InsertDecisionAndOutbox(
        SqliteDatabase database,
        DecisionEvent eventItem)
    {
        using var connection = database.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        using var decision = connection.CreateCommand();
        decision.Transaction = transaction;
        decision.CommandText =
            """
            INSERT INTO decisions (
                decision_id, message_id, order_id, evaluated_version,
                outcome, reason_codes, validation_details, created_at)
            VALUES (
                $decisionId, $messageId, $orderId, $version,
                $outcome, '[]', '[]', $createdAt);
            """;
        decision.Parameters.AddWithValue("$decisionId", eventItem.DecisionId);
        decision.Parameters.AddWithValue("$messageId", eventItem.MessageId);
        decision.Parameters.AddWithValue("$orderId", eventItem.OrderId);
        decision.Parameters.AddWithValue("$version", eventItem.EvaluatedVersion);
        decision.Parameters.AddWithValue("$outcome", eventItem.Outcome);
        decision.Parameters.AddWithValue("$createdAt", eventItem.CreatedAt.ToString("O"));
        decision.ExecuteNonQuery();

        new OutboxRepository().InsertPending(
            connection,
            transaction,
            eventItem);
        transaction.Commit();
    }

    private sealed class FailingPublisher : IEventPublisher
    {
        public Task PublishAsync(
            DecisionEvent decisionEvent,
            CancellationToken cancellationToken = default)
        {
            throw new IOException("Publish failed.");
        }
    }
}

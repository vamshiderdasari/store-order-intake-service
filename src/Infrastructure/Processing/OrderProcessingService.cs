using System.Text.Json;
using Core.Configuration;
using Core.Decisions;
using Core.Events;
using Core.Validation;
using Infrastructure.Database;
using Infrastructure.Outbox;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Processing;

/// <summary>
/// Coordinates message parsing, transactional decisions, load updates, and event delivery.
/// </summary>
public sealed class OrderProcessingService
{
    private readonly SqliteDatabase _database;
    private readonly CapacityConfiguration _configuration;
    private readonly IEventPublisher _publisher;
    private readonly OrderMessageParser _parser;
    private readonly OrderMessageValidator _validator;
    private readonly OrderDecisionEngine _decisionEngine;
    private readonly IOrderProcessingLogger _logger;
    private readonly string? _deadLetterPath;
    private readonly OutboxRepository _outboxRepository;

    /// <summary>
    /// Creates a processor with persistence, configuration, publication, and logging services.
    /// </summary>
    public OrderProcessingService(
        SqliteDatabase database,
        CapacityConfiguration configuration,
        IEventPublisher publisher,
        string? deadLetterPath = null,
        IOrderProcessingLogger? logger = null,
        OutboxRepository? outboxRepository = null)
    {
        _database = database;
        _configuration = configuration;
        _publisher = publisher;
        _parser = new OrderMessageParser();
        _validator = new OrderMessageValidator(configuration);
        _decisionEngine = new OrderDecisionEngine(configuration);
        _logger = logger ?? new NullOrderProcessingLogger();
        _deadLetterPath = deadLetterPath;
        _outboxRepository = outboxRepository ?? new OutboxRepository();
    }

    /// <summary>Processes one JSON input, including ordered fixture batches.</summary>
    public Task<IReadOnlyList<ProcessingResult>> ProcessAsync(
        string input,
        CancellationToken cancellationToken = default)
    {
        // Parse first so uncorrelatable input is dead-lettered before a transaction begins.
        return ProcessAsync(_parser.Parse(input), cancellationToken);
    }

    /// <summary>Processes one JSON object and rejects batch-shaped HTTP input.</summary>
    public async Task<ProcessingResult> ProcessSingleAsync(
        string input,
        CancellationToken cancellationToken = default)
    {
        var results = await ProcessAsync(
            _parser.Parse(input, allowBatch: false),
            cancellationToken);
        return results.Single();
    }

    private async Task<IReadOnlyList<ProcessingResult>> ProcessAsync(
        OrderMessageParseResult parseResult,
        CancellationToken cancellationToken)
    {
        var results = new List<ProcessingResult>();

        foreach (var deadLetter in parseResult.DeadLetters)
        {
            _logger.Log($"Dead-lettered uncorrelatable input: {deadLetter.Reason}");
            if (!string.IsNullOrWhiteSpace(_deadLetterPath))
            {
                var directory = Path.GetDirectoryName(_deadLetterPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                await File.AppendAllTextAsync(
                    _deadLetterPath,
                    deadLetter.RawJson + Environment.NewLine,
                    cancellationToken);
            }

            results.Add(new ProcessingResult(
                "dead-letter",
                null,
                deadLetter.Reason));
        }

        foreach (var parsed in parseResult.Messages)
        {
            results.Add(await ProcessAsync(parsed, cancellationToken));
        }

        return results;
    }

    /// <summary>Processes an already-parsed message using the same transactional rules.</summary>
    public Task<ProcessingResult> ProcessAsync(
        OrderMessage message,
        CancellationToken cancellationToken = default)
    {
        var raw = JsonSerializer.Serialize(message);
        return ProcessAsync(
            new ParsedOrderMessage(raw, message, Array.Empty<string>()),
            cancellationToken);
    }

    private async Task<ProcessingResult> ProcessAsync(
        ParsedOrderMessage parsed,
        CancellationToken cancellationToken)
    {
        var message = parsed.Message;
        using var connection = _database.CreateConnection();
        await connection.OpenAsync(cancellationToken);
        using var begin = connection.CreateCommand();
        // Acquire SQLite's single-writer reservation before reads so concurrent decisions
        // cannot both evaluate capacity against the same committed totals.
        begin.CommandText = "BEGIN IMMEDIATE;";
        await begin.ExecuteNonQueryAsync(cancellationToken);
        DecisionEvent? decisionEvent = null;

        try
        {
            // Parsed correlation comes first; messageId duplicates return saved results.
            // Validation rejects malformed input before stale checks and business decisions.
            if (TryGetDuplicate(connection, message.MessageId, out var duplicate))
            {
                await ExecuteAsync(connection, "COMMIT;", cancellationToken);
                return new ProcessingResult("duplicate", duplicate, null);
            }

            var validation = _validator.Validate(message);
            var createdAt = DateTimeOffset.UtcNow;

            if (!validation.IsValid)
            {
                // Invalid input gets a saved correlated rejection but never advances
                // latest_processed_version, allowing a corrected version to be retried.
                var invalidDetails = validation.Details
                    .Concat(parsed.ParseDetails)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
                decisionEvent = DecisionEvent.Rejected(
                    message.MessageId,
                    message.OrderId,
                    message.Version,
                    new[] { OrderDecisionEngine.InvalidMessage },
                    invalidDetails,
                    createdAt);

                _logger.Log(
                    $"Correlatable invalid order '{message.OrderId}' " +
                    $"from message '{message.MessageId}': " +
                    string.Join("; ", validation.Details));

                InsertDecision(connection, decisionEvent);
                InsertProcessedMessage(connection, message.MessageId, decisionEvent);
                InsertOutbox(connection, decisionEvent);
            }
            else
            {
                var normalized = validation.NormalizedMessage!;
                var latestProcessedVersion = GetLatestProcessedVersion(
                    connection,
                    normalized.OrderId);
                if (latestProcessedVersion is not null &&
                    normalized.Version <= latestProcessedVersion.Value)
                {
                    await ExecuteAsync(connection, "COMMIT;", cancellationToken);
                    return new ProcessingResult(
                        "stale",
                        null,
                        null,
                        normalized.MessageId,
                        normalized.OrderId,
                        normalized.Version);
                }

                var payload = normalized.Payload;
                var acceptedPayload = GetAcceptedPayload(
                    connection,
                    normalized.OrderId);
                // Read the candidate bucket without releasing a different old bucket;
                // a moved order keeps its original reservation unless the move is accepted.
                var (committedOrders, committedItems) =
                    GetCommittedLoad(connection, payload.StoreId, payload.ShipDate);
                if (acceptedPayload is not null &&
                    acceptedPayload.StoreId == payload.StoreId &&
                    acceptedPayload.ShipDate == payload.ShipDate)
                {
                    // Exclude the prior reservation so a replacement is not counted twice.
                    var previousItemCount = acceptedPayload.Items.Sum(item => item.Qty);
                    if (committedOrders < 1 || committedItems < previousItemCount)
                    {
                        throw new InvalidOperationException(
                            "Committed load does not contain the accepted order reservation.");
                    }

                    committedOrders--;
                    committedItems -= previousItemCount;
                }

                var decision = _decisionEngine.Evaluate(
                    normalized,
                    committedOrders,
                    committedItems);

                if (decision.Accepted)
                {
                    decisionEvent = DecisionEvent.Accepted(
                        normalized.MessageId,
                        normalized.OrderId,
                        normalized.Version,
                        createdAt);

                    if (acceptedPayload is not null &&
                        (acceptedPayload.StoreId != payload.StoreId ||
                         acceptedPayload.ShipDate != payload.ShipDate))
                    {
                        // A moved order releases its old bucket only after acceptance in
                        // the destination bucket.
                        ReleaseCommittedLoad(connection, acceptedPayload);
                    }

                    UpsertAcceptedOrder(
                        connection,
                        normalized,
                        payload);
                    SetCommittedLoad(
                        connection,
                        payload.StoreId,
                        payload.ShipDate,
                        committedOrders + 1,
                        committedItems + payload.Items.Sum(item => item.Qty));
                }
                else
                {
                    // Rejection advances the watermark but preserves the previous accepted payload
                    // and load, including when the candidate moved to another store or date.
                    decisionEvent = DecisionEvent.Rejected(
                        normalized.MessageId,
                        normalized.OrderId,
                        normalized.Version,
                        decision.ReasonCodes,
                        Array.Empty<string>(),
                        createdAt);

                    UpsertRejectedOrder(
                        connection,
                        normalized.OrderId,
                        normalized.Version);
                }

                // Decision, processed-message result, load/order state, and outbox intent
                // commit together so retries cannot leave a partial decision.
                // Persist publication intent in the same commit; publish only after commit.
                InsertDecision(connection, decisionEvent);
                InsertProcessedMessage(connection, normalized.MessageId, decisionEvent);
                InsertOutbox(connection, decisionEvent);
            }

            await ExecuteAsync(connection, "COMMIT;", cancellationToken);
        }
        catch
        {
            await ExecuteAsync(connection, "ROLLBACK;", cancellationToken);
            throw;
        }

        if (decisionEvent is null)
        {
            throw new InvalidOperationException("Processing did not create a decision.");
        }

        // Publishing follows commit because the external sink cannot join the SQLite transaction.
        await _publisher.PublishAsync(decisionEvent, cancellationToken);
        using var mark = connection.CreateCommand();
        mark.CommandText =
            """
            UPDATE outbox
            SET delivery_status = 'delivered', last_error = NULL
            WHERE event_id = $eventId;
            """;
        mark.Parameters.AddWithValue("$eventId", decisionEvent.EventId);
        await mark.ExecuteNonQueryAsync(cancellationToken);

        return new ProcessingResult(
            decisionEvent.Outcome,
            decisionEvent,
            null);
    }

    private static bool TryGetDuplicate(
        SqliteConnection connection,
        string messageId,
        out DecisionEvent? duplicate)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT original_decision FROM processed_messages WHERE message_id = $messageId;";
        command.Parameters.AddWithValue("$messageId", messageId);
        var serialized = command.ExecuteScalar();
        if (serialized is null || serialized is DBNull)
        {
            duplicate = null;
            return false;
        }

        duplicate = JsonSerializer.Deserialize<DecisionEvent>(
            Convert.ToString(serialized)!,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        return true;
    }

    private static void InsertDecision(
        SqliteConnection connection,
        DecisionEvent decisionEvent)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO decisions (
                decision_id, message_id, order_id, evaluated_version,
                outcome, reason_codes, validation_details, created_at)
            VALUES (
                $decisionId, $messageId, $orderId, $version,
                $outcome, $reasonCodes, $validationDetails, $createdAt);
            """;
        command.Parameters.AddWithValue("$decisionId", decisionEvent.DecisionId);
        command.Parameters.AddWithValue("$messageId", decisionEvent.MessageId);
        command.Parameters.AddWithValue("$orderId", decisionEvent.OrderId);
        command.Parameters.AddWithValue("$version", decisionEvent.EvaluatedVersion);
        command.Parameters.AddWithValue("$outcome", decisionEvent.Outcome);
        command.Parameters.AddWithValue("$reasonCodes",
            JsonSerializer.Serialize(decisionEvent.ReasonCodes));
        command.Parameters.AddWithValue("$validationDetails",
            JsonSerializer.Serialize(decisionEvent.ValidationDetails));
        command.Parameters.AddWithValue("$createdAt",
            decisionEvent.CreatedAt.ToString("O"));
        command.ExecuteNonQuery();
    }

    private static void InsertProcessedMessage(
        SqliteConnection connection,
        string messageId,
        DecisionEvent decisionEvent)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO processed_messages (message_id, original_decision)
            VALUES ($messageId, $decision);
            """;
        command.Parameters.AddWithValue("$messageId", messageId);
        command.Parameters.AddWithValue("$decision", decisionEvent.Serialize());
        command.ExecuteNonQuery();
    }

    private static void InsertOutbox(
        SqliteConnection connection,
        DecisionEvent decisionEvent)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO outbox (
                event_id, decision_id, event_type, serialized_event,
                delivery_status, attempts, last_error)
            VALUES (
                $eventId, $decisionId, $eventType, $serializedEvent,
                'pending', 0, NULL);
            """;
        command.Parameters.AddWithValue("$eventId", decisionEvent.EventId);
        command.Parameters.AddWithValue("$decisionId", decisionEvent.DecisionId);
        command.Parameters.AddWithValue("$eventType", decisionEvent.EventType);
        command.Parameters.AddWithValue("$serializedEvent", decisionEvent.Serialize());
        command.ExecuteNonQuery();
    }

    private static (int Orders, int Items) GetCommittedLoad(
        SqliteConnection connection,
        string storeId,
        DateOnly shipDate)
    {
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
        return reader.Read()
            ? (reader.GetInt32(0), reader.GetInt32(1))
            : (0, 0);
    }

    private static int? GetLatestProcessedVersion(
        SqliteConnection connection,
        string orderId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT latest_processed_version FROM orders WHERE order_id = $orderId;";
        command.Parameters.AddWithValue("$orderId", orderId);
        var value = command.ExecuteScalar();
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }

    private static OrderPayload? GetAcceptedPayload(
        SqliteConnection connection,
        string orderId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT accepted_payload FROM orders WHERE order_id = $orderId;";
        command.Parameters.AddWithValue("$orderId", orderId);
        var serialized = command.ExecuteScalar();
        if (serialized is null or DBNull)
        {
            return null;
        }

        var json = Convert.ToString(serialized);
        if (json is null)
        {
            throw new InvalidOperationException(
                "Accepted order payload could not be read from the database.");
        }

        return JsonSerializer.Deserialize<OrderPayload>(json)
            ?? throw new InvalidOperationException(
                "Accepted order payload could not be deserialized.");
    }

    private static void SetCommittedLoad(
        SqliteConnection connection,
        string storeId,
        DateOnly shipDate,
        int orders,
        int items)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO committed_load (store_id, ship_date, orders, items)
            VALUES ($storeId, $shipDate, $orders, $items)
            ON CONFLICT(store_id, ship_date)
            DO UPDATE SET orders = excluded.orders, items = excluded.items;
            """;
        command.Parameters.AddWithValue("$storeId", storeId);
        command.Parameters.AddWithValue("$shipDate", shipDate.ToString("yyyy-MM-dd"));
        command.Parameters.AddWithValue("$orders", orders);
        command.Parameters.AddWithValue("$items", items);
        command.ExecuteNonQuery();
    }

    private static void ReleaseCommittedLoad(
        SqliteConnection connection,
        OrderPayload acceptedPayload)
    {
        var (orders, items) = GetCommittedLoad(
            connection,
            acceptedPayload.StoreId,
            acceptedPayload.ShipDate);
        var acceptedItems = acceptedPayload.Items.Sum(item => item.Qty);
        if (orders < 1 || items < acceptedItems)
        {
            throw new InvalidOperationException(
                "Committed load does not contain the accepted order reservation.");
        }

        SetCommittedLoad(
            connection,
            acceptedPayload.StoreId,
            acceptedPayload.ShipDate,
            orders - 1,
            items - acceptedItems);
    }

    private static void UpsertAcceptedOrder(
        SqliteConnection connection,
        OrderMessage message,
        OrderPayload payload)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO orders (
                order_id, latest_processed_version, accepted_version, accepted_payload)
            VALUES ($orderId, $version, $version, $payload)
            ON CONFLICT(order_id)
            DO UPDATE SET
                latest_processed_version = $version,
                accepted_version = $version,
                accepted_payload = $payload;
            """;
        command.Parameters.AddWithValue("$orderId", message.OrderId);
        command.Parameters.AddWithValue("$version", message.Version);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(payload));
        command.ExecuteNonQuery();
    }

    private static void UpsertRejectedOrder(
        SqliteConnection connection,
        string orderId,
        int version)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO orders (
                order_id, latest_processed_version, accepted_version, accepted_payload)
            VALUES ($orderId, $version, NULL, NULL)
            ON CONFLICT(order_id)
            DO UPDATE SET latest_processed_version =
                CASE
                    WHEN excluded.latest_processed_version >
                         orders.latest_processed_version
                    THEN excluded.latest_processed_version
                    ELSE orders.latest_processed_version
                END;
            """;
        command.Parameters.AddWithValue("$orderId", orderId);
        command.Parameters.AddWithValue("$version", version);
        command.ExecuteNonQuery();
    }

    private static async Task ExecuteAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

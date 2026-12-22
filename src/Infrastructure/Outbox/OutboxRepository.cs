using Microsoft.Data.Sqlite;
using Core.Events;

namespace Infrastructure.Outbox;

/// <summary>Persists and retrieves pending decision events for reliable publication.</summary>
public sealed class OutboxRepository
{
    /// <summary>Stores a pending event in the same transaction as its decision.</summary>
    public void InsertPending(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DecisionEvent decisionEvent)
    {
        // The decision transaction stores intent before any external publication can fail.
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            INSERT INTO outbox (
                event_id, decision_id, event_type, serialized_event,
                delivery_status, attempts, last_error)
            VALUES (
                $eventId, $decisionId, $eventType, $serializedEvent,
                'pending', 0, NULL)
            ON CONFLICT(event_id) DO NOTHING;
            """;
        command.Parameters.AddWithValue("$eventId", decisionEvent.EventId);
        command.Parameters.AddWithValue("$decisionId", decisionEvent.DecisionId);
        command.Parameters.AddWithValue("$eventType", decisionEvent.EventType);
        command.Parameters.AddWithValue("$serializedEvent", decisionEvent.Serialize());
        command.ExecuteNonQuery();
    }

    /// <summary>Returns pending events in deterministic order for dispatch.</summary>
    public IReadOnlyList<OutboxRow> GetPending(SqliteConnection connection)
    {
        var rows = new List<OutboxRow>();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT event_id, decision_id, event_type, serialized_event,
                   delivery_status, attempts, last_error
            FROM outbox
            WHERE delivery_status = 'pending'
            ORDER BY event_id;
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new OutboxRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetInt32(5),
                reader.IsDBNull(6) ? null : reader.GetString(6)));
        }

        return rows;
    }

    /// <summary>Marks an event delivered after the publisher acknowledges it.</summary>
    public void MarkDelivered(
        SqliteConnection connection,
        string eventId)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE outbox
            SET delivery_status = 'delivered', last_error = NULL
            WHERE event_id = $eventId;
            """;
        command.Parameters.AddWithValue("$eventId", eventId);
        command.ExecuteNonQuery();
    }

    /// <summary>Records a failed delivery attempt while leaving the event pending.</summary>
    public void RecordFailure(
        SqliteConnection connection,
        string eventId,
        string error)
    {
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE outbox
            SET attempts = attempts + 1, last_error = $error
            WHERE event_id = $eventId;
            """;
        command.Parameters.AddWithValue("$eventId", eventId);
        command.Parameters.AddWithValue("$error", error);
        command.ExecuteNonQuery();
    }
}

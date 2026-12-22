using System.Text.Json;
using Core.Events;
using Infrastructure.Database;

namespace Infrastructure.Outbox;

/// <summary>Delivers pending outbox events and records acknowledgement or retry failure.</summary>
public sealed class OutboxDispatcher
{
    private readonly SqliteDatabase _database;
    private readonly IEventPublisher _publisher;
    private readonly OutboxRepository _repository;

    public OutboxDispatcher(
        SqliteDatabase database,
        IEventPublisher publisher,
        OutboxRepository? repository = null)
    {
        _database = database;
        _publisher = publisher;
        _repository = repository ?? new OutboxRepository();
    }

    /// <summary>
    /// Publishes pending events and marks acknowledged rows delivered.
    /// </summary>
    public async Task DrainAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _database.CreateConnection();
        await connection.OpenAsync(cancellationToken);

        // Outbox rows remain the retry source until the publisher acknowledges delivery.
        foreach (var row in _repository.GetPending(connection))
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var decisionEvent = JsonSerializer.Deserialize<DecisionEvent>(
                    row.SerializedEvent,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });
                if (decisionEvent is null)
                {
                    throw new InvalidDataException("Outbox event JSON could not be deserialized.");
                }

                await _publisher.PublishAsync(decisionEvent, cancellationToken);
                _repository.MarkDelivered(connection, row.EventId);
            }
            catch (Exception exception) when (
                exception is IOException ||
                exception is InvalidOperationException ||
                exception is JsonException ||
                exception is InvalidDataException)
            {
                _repository.RecordFailure(connection, row.EventId, exception.Message);
            }
        }
    }
}

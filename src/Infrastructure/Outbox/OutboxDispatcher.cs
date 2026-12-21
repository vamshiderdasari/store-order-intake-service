using System.Text.Json;
using Core.Events;
using Infrastructure.Database;

namespace Infrastructure.Outbox;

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

    public async Task DrainAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _database.CreateConnection();
        await connection.OpenAsync(cancellationToken);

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

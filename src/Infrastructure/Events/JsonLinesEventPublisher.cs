using System.Text;
using System.Text.Json;
using Core.Events;

namespace Infrastructure.Events;

/// <summary>Appends serialized decisions once per event ID to a JSON-lines file.</summary>
public sealed class JsonLinesEventPublisher : IEventPublisher
{
    private readonly object _sync = new();
    private readonly string _filePath;

    /// <summary>Creates a publisher for the specified JSON-lines output file.</summary>
    public JsonLinesEventPublisher(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath))
        {
            throw new ArgumentException("JSON-lines file path is required.", nameof(filePath));
        }

        _filePath = Path.GetFullPath(filePath);
    }

    /// <summary>Appends a decision unless its stable event ID is already present.</summary>
    public Task PublishAsync(
        DecisionEvent decisionEvent,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var existingIds = ReadExistingEventIds();
            if (existingIds.Contains(decisionEvent.EventId))
            {
                return Task.CompletedTask;
            }

            // The committed outbox can retry after a crash, so the file sink deduplicates by ID.
            using var stream = new FileStream(
                _filePath,
                FileMode.Append,
                FileAccess.Write,
                FileShare.Read);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false));
            writer.WriteLine(decisionEvent.Serialize());
        }

        return Task.CompletedTask;
    }

    private HashSet<string> ReadExistingEventIds()
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(_filePath))
        {
            return ids;
        }

        foreach (var line in File.ReadLines(_filePath))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.TryGetProperty("eventId", out var eventId))
                {
                    var value = eventId.GetString();
                    if (!string.IsNullOrEmpty(value))
                    {
                        ids.Add(value);
                    }
                }
            }
            catch (JsonException)
            {
                // Existing lines are ignored until repaired; a malformed legacy line
                // must not prevent later valid decisions from being appended.
            }
        }

        return ids;
    }
}

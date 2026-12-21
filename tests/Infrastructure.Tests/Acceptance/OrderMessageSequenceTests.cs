using Core.Configuration;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.Data.Sqlite;
using Xunit.Abstractions;

namespace Infrastructure.Tests.Acceptance;

public sealed class OrderMessageSequenceTests
{
    private readonly ITestOutputHelper _output;

    public OrderMessageSequenceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task FixtureSequenceMatchesAllSpecifiedOutcomes()
    {
        var root = FindRepositoryRoot();
        var databasePath = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.db");
        var database = new SqliteDatabase(databasePath);
        database.Initialize();
        var publisher = new InMemoryEventPublisher();
        var configuration = CapacityConfigurationLoader.Load(
            Path.Combine(root, "data", "capacity-config.json"));
        var service = new OrderProcessingService(database, configuration, publisher);

        try
        {
            var fixture = await File.ReadAllTextAsync(
                Path.Combine(root, "data", "order-messages.json"));
            var parsed = new OrderMessageParser().Parse(fixture);
            Assert.Empty(parsed.DeadLetters);
            Assert.Equal(16, parsed.Messages.Count);

            var results = await service.ProcessAsync(fixture);
            Assert.Equal(16, results.Count);

            var expected = new[]
            {
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("duplicate"),
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("stale"),
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("rejected", "NO_ORDER_CAPACITY"),
                new ExpectedOutcome("rejected", "PAST_CUTOFF"),
                new ExpectedOutcome("rejected", "STORE_SHUT_OFF"),
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("rejected", "CARRIER_UNAVAILABLE"),
                new ExpectedOutcome("rejected", "PAST_CUTOFF"),
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("rejected", "NO_ITEM_CAPACITY"),
                new ExpectedOutcome("accepted"),
                new ExpectedOutcome("rejected", "INVALID_MESSAGE"),
                new ExpectedOutcome("rejected", "NO_ORDER_CAPACITY", "NO_ITEM_CAPACITY")
            };
            var rows = new List<string>
            {
                "| Message | Order | Result | Reason codes | Validation details |",
                "|---|---|---|---|---|"
            };

            for (var index = 0; index < expected.Length; index++)
            {
                var message = parsed.Messages[index].Message;
                var result = results[index];
                var expectation = expected[index];
                Assert.Equal(expectation.Status, result.Status);

                if (result.Decision is not null)
                {
                    Assert.Equal(expectation.ReasonCodes, result.Decision.ReasonCodes);
                }
                else
                {
                    Assert.Empty(expectation.ReasonCodes);
                }

                if (message.MessageId == "m-015")
                {
                    Assert.Equal(
                        new[]
                        {
                            "payload.storeId: unknown configured store",
                            "payload.items[100-999].qty: must be positive"
                        },
                        result.Decision!.ValidationDetails);
                }

                var decision = result.Decision;
                var resultLabel = result.Status == "duplicate"
                    ? $"duplicate ({decision?.Outcome})"
                    : result.Status;
                rows.Add(
                    $"| {Escape(message.MessageId)} | {Escape(message.OrderId)} | " +
                    $"{Escape(resultLabel)} | " +
                    $"{Escape(string.Join(", ", decision?.ReasonCodes ?? Array.Empty<string>()))} | " +
                    $"{Escape(string.Join("; ", decision?.ValidationDetails ?? Array.Empty<string>()))} |");
            }

            Assert.Equal(results[0].Decision!.DecisionId, results[1].Decision!.DecisionId);
            Assert.Null(results[3].Decision);
            Assert.Equal(14, publisher.PublishedEvents.Count);
            Assert.Equal(14, ReadScalar(database, "SELECT COUNT(*) FROM decisions;"));
            Assert.Equal(14, ReadScalar(database, "SELECT COUNT(*) FROM outbox;"));
            Assert.Equal(3, ReadScalar(
                database,
                "SELECT orders FROM committed_load WHERE store_id = '101' AND ship_date = '2026-11-23';"));
            Assert.Equal(10, ReadScalar(
                database,
                "SELECT items FROM committed_load WHERE store_id = '101' AND ship_date = '2026-11-23';"));

            var markdown = string.Join(Environment.NewLine, rows) + Environment.NewLine;
            _output.WriteLine(markdown);
            var outputDirectory = Path.Combine(
                root,
                "tests",
                "Infrastructure.Tests",
                "TestResults");
            Directory.CreateDirectory(outputDirectory);
            await File.WriteAllTextAsync(
                Path.Combine(outputDirectory, "order-message-outcomes.md"),
                markdown);
        }
        finally
        {
            DeleteDatabase(databasePath);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null &&
               !File.Exists(Path.Combine(directory.FullName, "data", "order-messages.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new FileNotFoundException("Could not locate the order message fixture.");
    }

    private static string Escape(string value)
    {
        return value.Replace("|", "\\|", StringComparison.Ordinal);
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

    private sealed record ExpectedOutcome(string Status, params string[] ReasonCodes);
}

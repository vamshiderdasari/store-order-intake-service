using System.Reflection;
using System.Text;
using System.Text.Json;
using Core.Configuration;
using Core.Events;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Processing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Http;

namespace Functions.Tests;

public sealed class ProcessMessageFunctionTests
{
    [Fact]
    public async Task ValidMessageReturnsDecisionAndUsesExactPostRoute()
    {
        using var harness = CreateHarness();

        var response = await SendAsync(harness, ValidMessage("m-valid", "O-valid", 1));

        var result = Assert.IsType<OkObjectResult>(response);
        var decision = Assert.IsType<DecisionEvent>(result.Value);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal("accepted", decision.Outcome);
        Assert.Single(harness.Publisher.PublishedEvents);

        var method = typeof(ProcessMessageFunction).GetMethod(nameof(ProcessMessageFunction.Run))
            ?? throw new InvalidOperationException("ProcessMessage function method was not found.");
        var function = method.GetCustomAttribute<FunctionAttribute>();
        var trigger = method.GetParameters()
            .SelectMany(parameter => parameter.GetCustomAttributes<HttpTriggerAttribute>())
            .Single();
        Assert.NotNull(function);
        Assert.Equal("messages", trigger.Route);
        Assert.True(trigger.Methods?.Contains("post") ?? false);
    }

    [Fact]
    public async Task CorrelatableInvalidMessageReturnsRejectedDecisionWithDetails()
    {
        using var harness = CreateHarness();
        const string message =
            """
            {
              "messageId": "m-invalid",
              "type": "OrderCreated",
              "orderId": "O-invalid",
              "version": 1,
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "2026-11-23",
                "items": [{ "sku": "SKU-1", "qty": 0 }]
              }
            }
            """;

        var response = await SendAsync(harness, message);

        var result = Assert.IsType<OkObjectResult>(response);
        var decision = Assert.IsType<DecisionEvent>(result.Value);
        Assert.Equal(StatusCodes.Status200OK, result.StatusCode);
        Assert.Equal("rejected", decision.Outcome);
        Assert.Contains("INVALID_MESSAGE", decision.ReasonCodes);
        Assert.NotEmpty(decision.ValidationDetails);
    }

    [Fact]
    public async Task DuplicateReturnsOriginalDecisionAndStaleReturnsVersionContext()
    {
        using var harness = CreateHarness();
        const string duplicateMessage = """
            {
              "messageId": "m-duplicate",
              "type": "OrderCreated",
              "orderId": "O-duplicate",
              "version": 1,
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "2026-11-23",
                "items": [{ "sku": "SKU-1", "qty": 1 }]
              }
            }
            """;

        var original = Assert.IsType<OkObjectResult>(
            await SendAsync(harness, duplicateMessage));
        var duplicate = Assert.IsType<OkObjectResult>(
            await SendAsync(harness, duplicateMessage));
        Assert.Equal(
            Assert.IsType<DecisionEvent>(original.Value).DecisionId,
            Assert.IsType<DecisionEvent>(duplicate.Value).DecisionId);

        await SendAsync(harness, ValidMessage("m-v2", "O-versioned", 2));
        var stale = Assert.IsType<OkObjectResult>(
            await SendAsync(harness, ValidMessage("m-v1", "O-versioned", 1)));
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(stale.Value));
        Assert.Equal("stale", document.RootElement.GetProperty("status").GetString());
        Assert.Equal("m-v1", document.RootElement.GetProperty("messageId").GetString());
        Assert.Equal("O-versioned", document.RootElement.GetProperty("orderId").GetString());
        Assert.Equal(1, document.RootElement.GetProperty("version").GetInt32());
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"messageId":"m-no-order","type":"OrderCreated"}""")]
    public async Task UncorrelatableInputReturnsBadRequestAndIsLoggedAndDeadLettered(
        string input)
    {
        using var harness = CreateHarness();

        var response = await SendAsync(harness, input);

        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsType<BadRequestObjectResult>(response).StatusCode);
        Assert.Single(harness.Logger.Messages);
        Assert.Equal(input, File.ReadAllLines(harness.DeadLetterPath).Single());
        Assert.Empty(harness.Publisher.PublishedEvents);
    }

    private static async Task<IActionResult> SendAsync(Harness harness, string body)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));
        return await harness.Function.Run(context.Request, CancellationToken.None);
    }

    private static string ValidMessage(string messageId, string orderId, int version)
    {
        return $$"""
            {
              "messageId": "{{messageId}}",
              "type": "OrderCreated",
              "orderId": "{{orderId}}",
              "version": {{version}},
              "sentAt": "2026-11-22T14:00:00Z",
              "payload": {
                "storeId": "101",
                "carrier": "PARCEL",
                "shipDate": "2026-11-23",
                "items": [{ "sku": "SKU-1", "qty": 1 }]
              }
            }
            """;
    }

    private static Harness CreateHarness()
    {
        return new Harness();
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

    private sealed class Harness : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            $"store-order-intake-{Guid.NewGuid():N}");

        public Harness()
        {
            Directory.CreateDirectory(_directory);
            var database = new SqliteDatabase(Path.Combine(_directory, "orders.db"));
            database.Initialize();
            Publisher = new InMemoryEventPublisher();
            Logger = new RecordingLogger();
            DeadLetterPath = Path.Combine(_directory, "dead-letter.jsonl");
            var configuration = CapacityConfigurationLoader.Load(
                FindRepositoryFile("data", "capacity-config.json"));
            var processingService = new OrderProcessingService(
                database,
                configuration,
                Publisher,
                DeadLetterPath,
                Logger);
            Function = new ProcessMessageFunction(processingService);
        }

        public ProcessMessageFunction Function { get; }

        public InMemoryEventPublisher Publisher { get; }

        public RecordingLogger Logger { get; }

        public string DeadLetterPath { get; }

        public void Dispose()
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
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

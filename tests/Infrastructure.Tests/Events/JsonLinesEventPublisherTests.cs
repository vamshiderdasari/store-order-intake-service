using Core.Events;
using Infrastructure.Events;

namespace Infrastructure.Tests.Events;

public sealed class JsonLinesEventPublisherTests
{
    [Fact]
    public async Task AppendWritesOneLinePerNewEvent()
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jsonl");
        try
        {
            var publisher = new JsonLinesEventPublisher(file);
            var accepted = DecisionEvent.Accepted(
                "m-1", "O-1", 1,
                new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

            await publisher.PublishAsync(accepted);

            Assert.Single(File.ReadLines(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task RestartAndRetrySuppressesExistingEventId()
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jsonl");
        try
        {
            var accepted = DecisionEvent.Accepted(
                "m-1", "O-1", 1,
                new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

            await new JsonLinesEventPublisher(file).PublishAsync(accepted);
            await new JsonLinesEventPublisher(file).PublishAsync(accepted);

            Assert.Single(File.ReadLines(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public async Task IndependentIdsAppendDistinctLines()
    {
        var file = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.jsonl");
        try
        {
            var publisher = new JsonLinesEventPublisher(file);
            var first = DecisionEvent.Accepted(
                "m-1", "O-1", 1,
                new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));
            var second = DecisionEvent.Accepted(
                "m-2", "O-2", 1,
                new DateTimeOffset(2026, 11, 22, 14, 0, 0, TimeSpan.Zero));

            await publisher.PublishAsync(first);
            await publisher.PublishAsync(second);

            Assert.Equal(2, File.ReadLines(file).Count());
        }
        finally
        {
            File.Delete(file);
        }
    }
}

using System.Text.Json;
using Core.Configuration;
using Infrastructure.Database;
using Infrastructure.Outbox;
using Infrastructure.Processing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Functions.Tests;

public sealed class HostStartupTests
{
    [Fact]
    public async Task Host_startup_registers_services_and_initializes_database()
    {
        var repositoryRoot = FindRepositoryRoot();
        var temporaryDirectory = Path.Combine(
            Path.GetTempPath(),
            $"store-order-intake-{Guid.NewGuid():N}");
        var databasePath = Path.Combine(temporaryDirectory, "orders.db");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabasePath"] = databasePath
            })
            .Build();
        var services = new ServiceCollection();
        HostServices.Configure(services, configuration, repositoryRoot);

        Directory.CreateDirectory(temporaryDirectory);
        try
        {
            using var provider = services.BuildServiceProvider();
            Assert.NotEmpty(provider.GetRequiredService<CapacityConfiguration>().Stores);
            Assert.IsType<OrderProcessingService>(
                provider.GetRequiredService<OrderProcessingService>());
            Assert.IsType<OutboxDispatcher>(provider.GetRequiredService<OutboxDispatcher>());

            var startup = Assert.Single(provider.GetServices<IHostedService>());
            await startup.StartAsync(CancellationToken.None);

            Assert.True(File.Exists(databasePath));
            await startup.StopAsync(CancellationToken.None);
        }
        finally
        {
            if (Directory.Exists(temporaryDirectory))
            {
                Directory.Delete(temporaryDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void Http_route_prefix_is_empty()
    {
        var hostJsonPath = Path.Combine(
            FindRepositoryRoot(),
            "src",
            "Functions",
            "host.json");
        using var document = JsonDocument.Parse(File.ReadAllText(hostJsonPath));

        Assert.Equal(
            string.Empty,
            document.RootElement
                .GetProperty("extensions")
                .GetProperty("http")
                .GetProperty("routePrefix")
                .GetString());
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "data", "capacity-config.json")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Could not locate repository test data.");
    }
}

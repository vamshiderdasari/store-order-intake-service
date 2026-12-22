using Core.Configuration;
using Core.Events;
using Core.Time;
using Infrastructure.Database;
using Infrastructure.Events;
using Infrastructure.Outbox;
using Infrastructure.Processing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>Registers processing services and initializes persistence at host startup.</summary>
public static class HostServices
{
    /// <summary>
    /// Configures dependency injection from repository defaults and host settings.
    /// </summary>
    public static void Configure(
        IServiceCollection services,
        IConfiguration configuration,
        string? repositoryRoot = null)
    {
        services.AddLogging();
        services.AddSingleton<CutoffCalculator>();

        var root = repositoryRoot is null
            ? FindRepositoryRoot()
            : Path.GetFullPath(repositoryRoot);
        var configurationPath = ResolvePath(
            configuration["CapacityConfigurationPath"],
            root,
            Path.Combine("data", "capacity-config.json"));
        var databasePath = ResolvePath(
            configuration["DatabasePath"],
            root,
            Path.Combine(".local", "store-order-intake.db"));
        var decisionsPath = ResolvePath(
            configuration["DecisionEventsPath"],
            root,
            Path.Combine(".local", "decisions.jsonl"));
        var deadLetterPath = ResolvePath(
            configuration["DeadLetterPath"],
            root,
            Path.Combine(".local", "dead-letter.jsonl"));

        services.AddSingleton(_ => CapacityConfigurationLoader.Load(configurationPath));
        services.AddSingleton(new SqliteDatabase(databasePath));
        services.AddSingleton<IEventPublisher>(_ => new JsonLinesEventPublisher(decisionsPath));
        services.AddSingleton<IOrderProcessingLogger>(provider =>
            new ProcessingLogger(provider.GetRequiredService<ILogger<OrderProcessingService>>()));
        services.AddSingleton<OrderProcessingService>(provider =>
            new OrderProcessingService(
                provider.GetRequiredService<SqliteDatabase>(),
                provider.GetRequiredService<CapacityConfiguration>(),
                provider.GetRequiredService<IEventPublisher>(),
                deadLetterPath,
                provider.GetRequiredService<IOrderProcessingLogger>()));
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService<InfrastructureStartupService>();
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "data", "capacity-config.json")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException(
            "Could not locate the repository capacity configuration file.");
    }

    private static string ResolvePath(string? configuredPath, string root, string defaultPath)
    {
        var path = configuredPath ?? defaultPath;
        return Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(root, path));
    }

    private sealed class ProcessingLogger(ILogger<OrderProcessingService> logger)
        : IOrderProcessingLogger
    {
        /// <summary>Writes processing diagnostics through the host logger.</summary>
        public void Log(string message)
        {
            logger.LogInformation("{ProcessingMessage}", message);
        }
    }

    private sealed class InfrastructureStartupService(
        SqliteDatabase database,
        OutboxDispatcher outboxDispatcher) : IHostedService
    {
        /// <summary>
        /// Initializes the database and retries pending event publication on startup.
        /// </summary>
        public async Task StartAsync(CancellationToken cancellationToken)
        {
            database.Initialize();
            await outboxDispatcher.DrainAsync(cancellationToken);
        }

        /// <summary>Completes host shutdown without additional background work.</summary>
        public Task StopAsync(CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }
    }
}

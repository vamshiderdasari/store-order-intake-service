using Microsoft.Data.Sqlite;

namespace Infrastructure.Database;

/// <summary>Creates SQLite connections and initializes the local order-processing schema.</summary>
public sealed class SqliteDatabase
{
    private readonly int _busyTimeoutMilliseconds;

    /// <summary>
    /// Creates a database helper for the given file path and bounded busy timeout.
    /// </summary>
    public SqliteDatabase(string databasePath, int busyTimeoutMilliseconds = 5000)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
        {
            throw new ArgumentException("A SQLite database path is required.", nameof(databasePath));
        }

        if (busyTimeoutMilliseconds < 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(busyTimeoutMilliseconds),
                "Busy timeout cannot be negative.");
        }

        DatabasePath = Path.GetFullPath(databasePath);
        _busyTimeoutMilliseconds = busyTimeoutMilliseconds;
    }

    /// <summary>Gets the normalized absolute path to the SQLite database file.</summary>
    public string DatabasePath { get; }

    /// <summary>
    /// Creates a helper using the repository's ignored local database path.
    /// </summary>
    public static SqliteDatabase CreateDefault()
    {
        var path = Path.Combine(
            Directory.GetCurrentDirectory(),
            ".local",
            "store-order-intake.db");
        return new SqliteDatabase(path);
    }

    /// <summary>Creates the database directory and applies the schema idempotently.</summary>
    public void Initialize()
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        using var connection = CreateConnection();
        connection.Open();

        using var busyTimeout = connection.CreateCommand();
        busyTimeout.CommandText =
            $"PRAGMA busy_timeout = {_busyTimeoutMilliseconds};";
        busyTimeout.ExecuteNonQuery();

        using var schemaCommand = connection.CreateCommand();
        schemaCommand.CommandText = LoadSchemaSql();
        schemaCommand.ExecuteNonQuery();
    }

    /// <summary>Creates a non-pooled connection with the configured busy timeout.</summary>
    public SqliteConnection CreateConnection()
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
            DefaultTimeout = _busyTimeoutMilliseconds / 1000
        };

        return new SqliteConnection(builder.ToString());
    }

    private static string LoadSchemaSql()
    {
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Database", "Schema.sql"),
            Path.Combine(AppContext.BaseDirectory, "Schema.sql"),
            Path.Combine(
                Directory.GetCurrentDirectory(),
                "src",
                "Infrastructure",
                "Database",
                "Schema.sql")
        };

        var schemaPath = candidates.FirstOrDefault(File.Exists);
        if (schemaPath is null)
        {
            throw new InvalidOperationException(
                "SQLite schema file 'Database/Schema.sql' could not be found.");
        }

        return File.ReadAllText(schemaPath);
    }
}

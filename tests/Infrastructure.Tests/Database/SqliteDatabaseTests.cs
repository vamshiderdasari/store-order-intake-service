using Infrastructure.Database;
using Microsoft.Data.Sqlite;

namespace Infrastructure.Tests.Database;

public class SqliteDatabaseTests
{
    [Fact]
    public void Startup_creates_database_and_schema_idempotently()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "state", "store.db");
        var database = new SqliteDatabase(path);

        database.Initialize();
        database.Initialize();

        Assert.True(File.Exists(path));

        using var connection = database.CreateConnection();
        connection.Open();
        var tables = ReadTableNames(connection);

        Assert.Contains("processed_messages", tables);
        Assert.Contains("orders", tables);
        Assert.Contains("committed_load", tables);
        Assert.Contains("decisions", tables);
        Assert.Contains("outbox", tables);
    }

    [Fact]
    public void Schema_rejects_negative_committed_load()
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            Guid.NewGuid() + ".db");
        var database = new SqliteDatabase(path);
        database.Initialize();

        using var connection = database.CreateConnection();
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO committed_load
                (store_id, ship_date, orders, items)
            VALUES
                ('101', '2026-11-23', -1, 0);
            """;

        Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
    }

    private static ISet<string> ReadTableNames(SqliteConnection connection)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT name
            FROM sqlite_master
            WHERE type = 'table';
            """;

        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names;
    }
}

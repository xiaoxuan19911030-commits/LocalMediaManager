using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

// Regression guard for the 1.7.2-1.7.7 periodic ~1 s tail latency. The Linux
// e_sqlite3 busy handler sleeps in whole seconds, so a read-only busy_timeout of
// 1000 ms or more turned a short WAL/lock collision into a fixed 1 s stall.
public sealed class SqliteReadOnlyBusyTimeoutTests
{
    [Fact]
    public async Task ReadOnlyConnectionsUseSubSecondBusyTimeout()
    {
        string root = CreateRoot();
        string database = Path.Combine(root, "test.db");
        try {
            await CreateDatabaseAsync(database);
            await using var reader = await OpenReadOnlyAsync(database, defaultTimeoutSeconds: 2);
            await using var query = reader.CreateCommand();
            query.CommandText = "PRAGMA busy_timeout;";
            long timeout = Convert.ToInt64(await query.ExecuteScalarAsync());
            Assert.Equal(SqlitePriority.ReadOnlyBusyTimeoutMilliseconds, timeout);
            Assert.InRange(timeout, 1, 999);
        }
        finally { Cleanup(root); }
    }

    [Fact]
    public async Task ShortWriterLockDoesNotProduceOneSecondReadStall()
    {
        string root = CreateRoot();
        string database = Path.Combine(root, "test.db");
        try {
            // Rollback journal mode makes the reader observe SQLITE_BUSY while
            // the writer holds an exclusive lock, reproducing the collision.
            await CreateDatabaseAsync(database, "PRAGMA journal_mode=DELETE;");
            await using var writer = new SqliteConnection($"Data Source={database};Cache=Private;Pooling=False");
            await writer.OpenAsync();
            await using (var begin = writer.CreateCommand()) {
                begin.CommandText = "BEGIN EXCLUSIVE; UPDATE ValuesTable SET Value='held' WHERE Id=1;";
                await begin.ExecuteNonQueryAsync();
            }

            await using var reader = await OpenReadOnlyAsync(database, defaultTimeoutSeconds: 2);
            Task release = Task.Run(async () => {
                await Task.Delay(100);
                await using var commit = writer.CreateCommand();
                commit.CommandText = "COMMIT;";
                await commit.ExecuteNonQueryAsync();
            });

            Stopwatch stopwatch = Stopwatch.StartNew();
            await using var query = reader.CreateCommand();
            query.CommandText = "SELECT Value FROM ValuesTable WHERE Id=1";
            object? value = await query.ExecuteScalarAsync();
            stopwatch.Stop();
            await release;

            Assert.Equal("held", value);
            Assert.True(stopwatch.ElapsedMilliseconds < 900,
                $"Short lock read waited {stopwatch.ElapsedMilliseconds} ms; expected no whole-second busy sleep.");
        }
        finally { Cleanup(root); }
    }

    private static string CreateRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-sqlite-readonly-busy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static async Task CreateDatabaseAsync(string database, string journalPragma = "PRAGMA journal_mode=WAL;")
    {
        await using var setup = new SqliteConnection($"Data Source={database};Cache=Private;Pooling=False");
        await setup.OpenAsync();
        await using var command = setup.CreateCommand();
        command.CommandText = journalPragma + " CREATE TABLE ValuesTable (Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO ValuesTable(Value) VALUES ('initial');";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<SqliteConnection> OpenReadOnlyAsync(string database, int defaultTimeoutSeconds)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = database, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private,
            Pooling = false, DefaultTimeout = defaultTimeoutSeconds,
        }.ToString());
        await connection.OpenAsync();
        await SqlitePriority.ConfigureConnectionAsync(connection, SqliteOpenMode.ReadOnly);
        return connection;
    }

    private static void Cleanup(string root)
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, true); } catch { }
    }
}

using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class SqlitePriorityRegressionTests
{
    [Fact]
    public async Task ForegroundActivityDefersBackgroundClaimsUntilQuiet()
    {
        using IDisposable lease = SqlitePriority.EnterForeground();
        Task waiting = SqlitePriority.WaitForBackgroundTurnAsync(CancellationToken.None);
        await Task.Delay(80);
        Assert.False(waiting.IsCompleted);

        lease.Dispose();
        await waiting.WaitAsync(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task ConcurrentBackgroundWritesYieldAfterBoundedBusyRetry()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-sqlite-priority-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string database = Path.Combine(root, "test.db");
        try {
            await using (var setup = await OpenAsync(database, 750)) {
                await using var command = setup.CreateCommand();
                command.CommandText = "CREATE TABLE ValuesTable (Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO ValuesTable(Value) VALUES ('initial'); PRAGMA journal_mode=WAL;";
                await command.ExecuteNonQueryAsync();
            }

            await using var writer = await OpenAsync(database, 750);
            await using var transaction = await writer.BeginTransactionAsync();
            await ExecuteAsync(writer, (SqliteTransaction)transaction, "UPDATE ValuesTable SET Value='held' WHERE Id=1");

            Task contender = SqliteBusyRetry.ExecuteAsync(async token => {
                await using var connection = await OpenAsync(database, 1);
                await ExecuteAsync(connection, null, "UPDATE ValuesTable SET Value='written' WHERE Id=1", token);
            });
            await Task.Delay(180);
            await transaction.RollbackAsync();
            await contender.WaitAsync(TimeSpan.FromSeconds(3));

            await using var verify = await OpenAsync(database, 750);
            await using var check = verify.CreateCommand();
            check.CommandText = "SELECT Value FROM ValuesTable WHERE Id=1";
            Assert.Equal("written", await check.ExecuteScalarAsync());
        }
        finally {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static async Task<SqliteConnection> OpenAsync(string path, int timeout)
    {
        var connection = new SqliteConnection($"Data Source={path};Cache=Private;Pooling=False;Default Timeout={timeout}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"PRAGMA busy_timeout={timeout};";
        await command.ExecuteNonQueryAsync();
        return connection;
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql,
        CancellationToken token = default)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(token);
    }
}

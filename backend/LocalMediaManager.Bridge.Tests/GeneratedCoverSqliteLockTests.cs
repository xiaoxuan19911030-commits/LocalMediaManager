using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class GeneratedCoverSqliteLockTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-generated-cover-lock-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE ValuesTable (Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO ValuesTable(Value) VALUES ('initial');";
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task BusyOperationIsSkippedAfterBoundedRetryAndDoesNotEscape()
    {
        await using var writer = await OpenAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        await ExecuteAsync(writer, (SqliteTransaction)transaction, "UPDATE ValuesTable SET Value='locked' WHERE Id=1");

        bool completed = await GeneratedCoverTaskService.TryBusyOperationAsync(
            "test write", async token => {
                await using var contender = await OpenAsync(token);
                await ExecuteAsync(contender, null, "UPDATE ValuesTable SET Value='contender' WHERE Id=1", token);
            }, CancellationToken.None, _ => { });

        Assert.False(completed);
        await transaction.RollbackAsync();
    }

    [Fact]
    public async Task OperationContinuesAfterLockIsReleased()
    {
        await using var writer = await OpenAsync();
        await using var transaction = await writer.BeginTransactionAsync();
        await ExecuteAsync(writer, (SqliteTransaction)transaction, "UPDATE ValuesTable SET Value='locked' WHERE Id=1");

        bool blocked = await GeneratedCoverTaskService.TryBusyOperationAsync(
            "test write", async token => {
                await using var contender = await OpenAsync(token);
                await ExecuteAsync(contender, null, "UPDATE ValuesTable SET Value='contender' WHERE Id=1", token);
            }, CancellationToken.None, _ => { });
        Assert.False(blocked);

        await transaction.RollbackAsync();
        bool completed = await GeneratedCoverTaskService.TryBusyOperationAsync(
            "test write", async token => {
                await using var contender = await OpenAsync(token);
                await ExecuteAsync(contender, null, "UPDATE ValuesTable SET Value='complete' WHERE Id=1", token);
            }, CancellationToken.None);

        Assert.True(completed);
    }

    [Fact]
    public async Task CancellationEscapesRetryWithoutLongDelay()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            GeneratedCoverTaskService.TryBusyOperationAsync(
                "cancelled operation", _ => Task.FromCanceled(cancellation.Token), cancellation.Token, null));
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token = default)
    {
        var connection = new SqliteConnection($"Data Source={Database};Cache=Private;Pooling=False;Default Timeout=1");
        await connection.OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA busy_timeout=1";
        command.CommandTimeout = 1;
        await command.ExecuteNonQueryAsync(token);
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

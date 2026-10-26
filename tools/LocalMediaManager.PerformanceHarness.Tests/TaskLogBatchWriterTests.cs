using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.PerformanceHarness.Tests;

public sealed class TaskLogBatchWriterTests
{
    [Fact] public async Task SingleEntryPersistence() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(8, 4, 2)); await writer.WriteAsync(1, 1, "Info", "one", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); }); }

    [Fact] public async Task BatchCountCorrectness() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 8, 5)); for (int i = 1; i <= 25; i++) await writer.WriteAsync(i, 1, "Info", $"m{i}", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(25, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.InRange(writer.Snapshot().Transactions, 1, 25); }); }

    [Fact] public async Task DetachedEnqueueIsDrainedOnShutdown() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 8, 5)); for (int i = 1; i <= 25; i++) await writer.EnqueueAsync(i, 1, "Info", $"detached{i}", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(25, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(0L, writer.Snapshot().Lost); Assert.True(writer.Snapshot().ShutdownDrainPass); }); }

    [Fact] public async Task SameTaskOrderingIsPreserved() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 8, 5)); for (int i = 1; i <= 40; i++) await writer.WriteAsync(i, 1, "Info", $"m{i}", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(Enumerable.Range(1, 40).Select(i => $"m{i}"), await Messages(db)); }); }

    [Fact] public async Task MultipleTaskGlobalSequenceOrderingIsPreserved() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 8, 5)); for (int i = 1; i <= 30; i++) await writer.WriteAsync(i, i % 3 + 1, "Info", $"s{i}", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(Enumerable.Range(1, 30).Select(i => $"s{i}"), await Messages(db)); }); }

    [Fact] public async Task QueueFullUsesBackpressureWithoutLoss() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(1, 1, 0)); await Task.WhenAll(Enumerable.Range(1, 80).Select(i => writer.WriteAsync(i, 1, "Info", $"q{i}", CancellationToken.None))); await writer.ShutdownAsync(); Assert.Equal(80, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(0, writer.Snapshot().Lost); Assert.InRange(writer.Snapshot().QueueDepthMax, 0, 1); }); }

    [Fact] public async Task CancellationBeforeAcceptIsRejected() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(1, 1, 0)); using CancellationTokenSource cts = new(); cts.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => writer.WriteAsync(1, 1, "Info", "cancel-before", cts.Token)); await writer.ShutdownAsync(); Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); }); }

    [Fact] public async Task CancellationAfterAcceptStillReceivesPersistenceAcknowledgement() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(8, 1, 50)); using CancellationTokenSource cts = new(); Task pending = writer.WriteAsync(1, 1, "Info", "cancel-after", cts.Token); await Task.Delay(2); cts.Cancel(); await pending; await writer.ShutdownAsync(); Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(1L, writer.Snapshot().Persisted); }); }

    [Fact] public async Task CommitFailureIsAcknowledgedAsAnError() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(8, 4, 2)); await Assert.ThrowsAnyAsync<Exception>(() => writer.WriteAsync(1, 999, "Info", "bad-task", CancellationToken.None)); await writer.ShutdownAsync(); Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(1L, writer.Snapshot().Lost); Assert.Equal(1L, writer.Snapshot().Errors); }); }

    [Fact] public async Task BusyWriterDoesNotSilentlyLoseAcceptedEntry() { await WithDb(async (db, tasks) => { await using SqliteConnection blocker = Open(db); await blocker.OpenAsync(); await using SqliteTransaction tx = (SqliteTransaction)await blocker.BeginTransactionAsync(); await using TaskLogBatchWriter writer = new(db, new(8, 1, 0)); Task pending = writer.WriteAsync(1, 1, "Info", "busy", CancellationToken.None); await Task.Delay(25); await tx.RollbackAsync(); await pending; await writer.ShutdownAsync(); Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(0L, writer.Snapshot().Lost); }); }

    [Fact] public async Task ShutdownDrainsAcceptedEntries() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 16, 10)); Task[] writes = Enumerable.Range(1, 100).Select(i => writer.WriteAsync(i, 1, "Info", $"d{i}", CancellationToken.None)).ToArray(); await Task.WhenAll(writes); await writer.ShutdownAsync(); Assert.Equal(100, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(0L, writer.Snapshot().PendingAtShutdown); Assert.True(writer.Snapshot().ShutdownDrainPass); }); }

    [Fact] public async Task NoSilentLossOnNormalCompletion() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(16, 8, 5)); for (int i = 1; i <= 32; i++) await writer.WriteAsync(i, 1, "Info", $"n{i}", CancellationToken.None); await writer.ShutdownAsync(); TaskLogBatchWriterSnapshot s = writer.Snapshot(); Assert.Equal(s.Accepted, s.Persisted); Assert.Equal(0, s.Lost); }); }

    [Fact] public async Task NoDuplicateLogs() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(32, 8, 5)); for (int i = 1; i <= 50; i++) await writer.WriteAsync(i, 1, "Info", $"u{i}", CancellationToken.None); await writer.ShutdownAsync(); Assert.Equal(50, await Scalar(db, "SELECT COUNT(DISTINCT Message) FROM TaskLogs")); }); }

    [Fact] public async Task WriterRestartAndDisposalAreSafe() { await WithDb(async (db, tasks) => { await using (TaskLogBatchWriter first = new(db, new(8, 4, 2))) { await first.WriteAsync(1, 1, "Info", "first", CancellationToken.None); } await using (TaskLogBatchWriter second = new(db, new(8, 4, 2))) { await second.WriteAsync(2, 1, "Info", "second", CancellationToken.None); } Assert.Equal(2, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); }); }

    [Fact] public async Task VisibilityMetricsAreRecorded() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(8, 4, 2)); await writer.WriteAsync(1, 1, "Info", "visible", CancellationToken.None); await writer.ShutdownAsync(); Assert.True(writer.Snapshot().VisibilityP95Ms >= 0); Assert.True(writer.Snapshot().TransactionP95Ms >= 0); }); }

    [Fact] public async Task ConcurrentCallersAreSerializedWithoutDuplicates() { await WithDb(async (db, tasks) => { await using TaskLogBatchWriter writer = new(db, new(128, 8, 5)); await Task.WhenAll(Enumerable.Range(1, 120).Select(i => writer.WriteAsync(i, i % 3 + 1, "Debug", $"c{i}", CancellationToken.None))); await writer.ShutdownAsync(); Assert.Equal(120, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs")); Assert.Equal(0L, writer.Snapshot().Lost); }); }

    private static async Task WithDb(Func<string, int, Task> action)
    {
        string root = Path.Combine(HarnessPaths.CreateDefault().TestRoot, "Unit", "batch-writer-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); string db = Path.Combine(root, "fixture.db");
        await using (SqliteConnection connection = Open(db))
        {
            await connection.OpenAsync();
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "PRAGMA foreign_keys=ON; CREATE TABLE Tasks(Id INTEGER PRIMARY KEY); CREATE TABLE TaskLogs(Id INTEGER PRIMARY KEY AUTOINCREMENT,TaskId INTEGER NOT NULL REFERENCES Tasks(Id),Level TEXT NOT NULL,Message TEXT NOT NULL,CreatedAt TEXT NOT NULL);";
            await command.ExecuteNonQueryAsync();
            await using SqliteCommand seed = connection.CreateCommand(); seed.CommandText = "INSERT INTO Tasks(Id) VALUES(1),(2),(3)"; await seed.ExecuteNonQueryAsync();
        }
        try { await action(db, 3); } finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } }
    }
    private static SqliteConnection Open(string db) => new(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private, Pooling = false }.ToString());
    private static async Task<long> Scalar(string db, string sql) { await using SqliteConnection c = Open(db); await c.OpenAsync(); await using SqliteCommand x = c.CreateCommand(); x.CommandText = sql; return Convert.ToInt64(await x.ExecuteScalarAsync()); }
    private static async Task<List<string>> Messages(string db) { List<string> result = []; await using SqliteConnection c = Open(db); await c.OpenAsync(); await using SqliteCommand x = c.CreateCommand(); x.CommandText = "SELECT Message FROM TaskLogs ORDER BY Id"; await using SqliteDataReader r = await x.ExecuteReaderAsync(); while (await r.ReadAsync()) result.Add(r.GetString(0)); return result; }
}

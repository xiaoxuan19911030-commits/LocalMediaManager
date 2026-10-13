using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;
using LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class ActorImageLockRecoveryTests
{
    [Fact]
    public async Task ActorReadRecoversAfterFirstBusyAttempt()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-actor-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string db = Path.Combine(root, "test.db");
        try {
            await using SqliteConnection holder = new(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
            await holder.OpenAsync();
            await using var command = holder.CreateCommand();
            command.CommandText = "CREATE TABLE Images(Id INTEGER,ActorId INTEGER,FilePath TEXT,SourceProvider TEXT,IsLocked INTEGER,IsPrimary INTEGER);";
            await command.ExecuteNonQueryAsync();
            command.CommandText = "BEGIN EXCLUSIVE";
            await command.ExecuteNonQueryAsync();
            // SQLite async calls execute synchronously; use a separate thread for the reader.
            using var foreground = SqlitePriority.EnterForeground();
            await using var images = new ImageAssetService(db, root);
            var busy = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            SqliteLockDiagnostics.BeginRuntimeSession("actor-recovery-test");
            SqliteLockDiagnostics.TestSink = line => { if (line.StartsWith("SQLiteBusyAttempt ")) busy.TrySetResult(); };
            Task<ImageAssetContent?> read = Task.Run(() => images.ResolveActorAsync(1));
            await busy.Task.WaitAsync(TimeSpan.FromSeconds(8));
            command.CommandText = "COMMIT";
            await command.ExecuteNonQueryAsync();
            Assert.Null(await read.WaitAsync(TimeSpan.FromSeconds(6)));
        } finally { SqliteLockDiagnostics.TestSink = null; SqliteLockDiagnostics.EndRuntimeSession("actor-recovery-test"); SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    [Fact]
    public async Task ActorReadHonorsCancellationUnderLock()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-actor-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        string db = Path.Combine(root, "test.db");
        try {
            await using SqliteConnection holder = new(new SqliteConnectionStringBuilder { DataSource = db, Pooling = false }.ToString());
            await holder.OpenAsync();
            await using var command = holder.CreateCommand();
            command.CommandText = "CREATE TABLE Images(Id INTEGER); BEGIN EXCLUSIVE;";
            await command.ExecuteNonQueryAsync();
            await using var images = new ImageAssetService(db, root);
            using var cancellation = new CancellationTokenSource(100);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Run(() => images.ResolveActorAsync(1, cancellation.Token)));
            command.CommandText = "ROLLBACK";
            await command.ExecuteNonQueryAsync();
        } finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }
}


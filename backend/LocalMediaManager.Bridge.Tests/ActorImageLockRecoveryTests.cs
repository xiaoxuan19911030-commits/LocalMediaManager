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

    [Fact]
    public async Task MovieImageImporterDoesNotOverwriteOrDemoteLockedUserAvatar()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-actor-importer-lock-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(root);
            string db = Path.Combine(root, "data", "LocalMediaManager.db");
            string imageRoot = Path.Combine(root, "images");
            Directory.CreateDirectory(imageRoot);
            string avatar = Path.Combine(imageRoot, "user-avatar.png");
            await File.WriteAllBytesAsync(avatar, [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4]);
            string at = DateTimeOffset.UtcNow.ToString("O");
            await using (SqliteConnection conn = new($"Data Source={db}")) {
                await conn.OpenAsync();
                await using SqliteCommand cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(10,'Locked Actor','LOCKED ACTOR','User',$at,$at);
                    INSERT INTO Images(MovieId,ActorId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,IsDerived,ValidationStatus,CreatedAt,UpdatedAt)
                    VALUES(NULL,10,'ActorAvatar',$avatar,1,'ManualUpload','User',1,0,'Valid',$at,$at);
                    """;
                cmd.Parameters.AddWithValue("$avatar", avatar);
                cmd.Parameters.AddWithValue("$at", at);
                await cmd.ExecuteNonQueryAsync();
            }

            int hits = 0;
            var importer = new MovieImageImporter(db, imageRoot, new CountingHttpFactory(() => Interlocked.Increment(ref hits)));
            MovieImageImportResult result = await importer.ImportActorImagesAsync(
                [new ActorImageMetadata("Locked Actor", "https://example.invalid/avatar.jpg")],
                "JavBus", 10, overwrite: true, CancellationToken.None);

            Assert.Equal(0, hits);
            Assert.Equal(0, result.ActorImagesDownloaded);
            await using SqliteConnection verify = new($"Data Source={db}");
            await verify.OpenAsync();
            await using SqliteCommand q = verify.CreateCommand();
            q.CommandText = "SELECT COUNT(*), MAX(FilePath), MAX(IsPrimary) FROM Images WHERE ActorId=10 AND ImageType='ActorAvatar'";
            await using var r = await q.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            Assert.Equal(1L, r.GetInt64(0));
            Assert.Equal(avatar, r.GetString(1));
            Assert.Equal(1L, r.GetInt64(2));
        } finally { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } }
    }

    private sealed class CountingHttpFactory(Action onSend) : System.Net.Http.IHttpClientFactory
    {
        public System.Net.Http.HttpClient CreateClient(string name) => new(new Handler(onSend), disposeHandler: true);
        private sealed class Handler(Action onSend) : System.Net.Http.HttpMessageHandler
        {
            protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
            {
                onSend();
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK));
            }
        }
    }
}


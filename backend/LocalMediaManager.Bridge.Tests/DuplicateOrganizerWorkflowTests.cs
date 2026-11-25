using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class DuplicateOrganizerWorkflowTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-duplicate-organizer-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string media1 = "";
    private string media2 = "";

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        media1 = Path.Combine(root, "DUP-001-a.mp4");
        media2 = Path.Combine(root, "DUP-001-b.mp4");
        await File.WriteAllBytesAsync(media1, [1, 2, 3]);
        await File.WriteAllBytesAsync(media2, [4, 5, 6]);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0010_DeletedMovieRatings.sql", "0011_RemoveRatingRetentionClearSetting.sql", "0013_DirectorMetadata.sql", "0016_MovieCoverCropSettings.sql", "0017_GeneratedCoverFallback.sql", "0018_MetadataAutoSyncFailureStats.sql", "0026_DeleteProtection.sql", "0027_TaskHistoryDismissals.sql", "0028_OrphanScanSnapshotLifetime.sql" }) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        string at = DateTimeOffset.UtcNow.ToString("O");
        await Execute(connection, """
            INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
            VALUES(1,'DUP-001','Keep',0,0,'pending','Test',$at,$at),(2,'DUP-001','Delete',0,0,'pending','Test',$at,$at)
            """, ("$at", at));
        await Execute(connection, """
            INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
            VALUES(1,1,$path1,$norm1,'DUP-001-a.mp4','.mp4',3,'Video','Test',1,'Present',$at,$at),
                  (2,2,$path2,$norm2,'DUP-001-b.mp4','.mp4',3,'Video','Test',1,'Present',$at,$at)
            """, ("$path1", media1), ("$norm1", Normalize(media1)), ("$path2", media2), ("$norm2", Normalize(media2)), ("$at", at));
        await Execute(connection, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(1,'keep','keep','User',$at,$at),(2,'delete','delete','User',$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at),(2,2,$at)", ("$at", at));
    }

    [Fact]
    public async Task LegacyMetadataPreviewRejectsBeforeUserDataChanges()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,Notes,UpdatedAt) VALUES(1,0,4,1,0,'keep note',$at),(2,0,5,1,0,'delete note',$at)", ("$at", at));
        }
        DuplicateOrganizerWorkflowService service = CreateService();

        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => service.PreviewAsync(new([new("code:DUP-001", 1, [1, 2])], "metadata", true)));
        await using SqliteConnection verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMetadata'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
    }

    [Fact]
    public async Task LegacyMetadataExecuteRejectsBeforeMergeOrQueue()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPlayedAt,UpdatedAt) VALUES(1,0,0,0,1,'2026-07-18T00:00:00Z',$at),(2,1,4,1,3,'2026-07-19T00:00:00Z',$at)", ("$at", at));
        }
        DuplicateOrganizerWorkflowService service = CreateService();
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => service.ExecuteAsync(new([new("code:DUP-001", 1, [1, 2])], "metadata", true, "legacy-token")));
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => service.ExecuteAsync(new([new("code:DUP-001", 1, [1, 2])], "media", true, "legacy-token", true)));

        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=2"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM UserMovieState WHERE MovieId=1 AND IsFavorite=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType IN ('DeleteMedia','DeleteMetadata')"));
        Assert.True(File.Exists(media1));
        Assert.True(File.Exists(media2));
    }

    [Fact]
    public async Task SamePathDuplicatePreviewAndExecutePreservesPhysicalFileMergesUserDataAndDeletesExtraRecord()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, "UPDATE MediaFiles SET FilePath=$shared,NormalizedPath=$norm,FileName='DUP-001-a.mp4' WHERE Id=2",
                ("$shared", media1), ("$norm", Normalize(media1)));
            await Execute(connection,
                "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPlayedAt,Notes,UpdatedAt) VALUES(1,0,0,0,1,'2026-07-18T00:00:00Z',NULL,$at),(2,1,5,1,4,'2026-07-20T00:00:00Z','shared note',$at)",
                ("$at", at));
        }

        var trackingDeleter = new TrackingPermanentFiles();
        using SafeDeleteWorkflowService safeDelete = CreateSafeDelete(trackingDeleter);
        var service = new DuplicateOrganizerWorkflowService(Database, safeDelete);

        // Normal (non-duplicate) permanent delete still strictly rejects shared video paths.
        var nonDupEx = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            safeDelete.PreviewAsync(new([2], "permanent", true)));
        Assert.Contains("引用，禁止删除", nonDupEx.Message);

        // Duplicate organizer preview marks the shared file WillDelete=false, Status="Shared", and allows merge+cleanup.
        DuplicateDeletePreview preview = await service.PreviewAsync(new([new("path:dup", 1, [1, 2])], "permanent", true));
        Assert.True(preview.CanExecute);
        Assert.Equal(0, preview.SafeDelete.EstimatedBytes);
        SafeDeleteMoviePreview moviePreview = Assert.Single(preview.SafeDelete.Items);
        SafeDeletePathPreview videoPreview = Assert.Single(moviePreview.Files, f => f.Kind == "Video");
        Assert.False(videoPreview.WillDelete);
        Assert.Equal("Shared", videoPreview.Status);
        Assert.Contains("保留磁盘原文件不动", videoPreview.Reason);

        SafeDeleteLaunchResult launched = await service.ExecuteAsync(new([new("path:dup", 1, [1, 2])], "permanent", true, preview.ConfirmationToken, true, 1));
        await safeDelete.StartAsync(CancellationToken.None);
        try {
            Assert.Equal("Completed", await AwaitTaskStatusAsync(launched.TaskId));
        } finally {
            await safeDelete.StopAsync(CancellationToken.None);
        }

        Assert.Empty(trackingDeleter.DeletedPaths);
        Assert.True(File.Exists(media1));
        Assert.Equal(new byte[] { 1, 2, 3 }, await File.ReadAllBytesAsync(media1));

        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=2"));
        Assert.Equal(1, await Scalar(verify, "SELECT COALESCE(IsFavorite,0) FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(5, await Scalar(verify, "SELECT CAST(COALESCE(UserRating,0) AS INTEGER) FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(5, await Scalar(verify, "SELECT COALESCE(PlayCount,0) FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal("shared note", await Text(verify, "SELECT Notes FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(2, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
    }

    private DuplicateOrganizerWorkflowService CreateService() => new(Database, CreateSafeDelete());
    private SafeDeleteWorkflowService CreateSafeDelete(IPermanentFileDeletion? permanent = null)
    {
        return new(Database, new ProductWriter(Database), new TaskLogService(Database), permanentFiles: permanent, orphanImageRoot: root);
    }
    private async Task<string?> AwaitTaskStatusAsync(long id)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true) {
            await Task.Delay(30, timeout.Token);
            await using SqliteConnection db = await Open();
            string? status = await Text(db, $"SELECT Status FROM Tasks WHERE Id={id}");
            if (status is not ("Pending" or "Running")) return status;
        }
    }
    private sealed class TrackingPermanentFiles : IPermanentFileDeletion
    {
        public List<string> DeletedPaths { get; } = [];
        public Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token) =>
            Task.FromResult(new PermanentFileIdentity(File.Exists(path) ? path : "missing", File.Exists(path) ? new FileInfo(path).Length : 0));
        public Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token)
        {
            DeletedPaths.Add(path);
            if (File.Exists(path)) File.Delete(path);
            return Task.CompletedTask;
        }
    }
    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } return Task.CompletedTask; }
    private async Task<SqliteConnection> Open() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static async Task<long> Scalar(SqliteConnection connection, string sql) { await using var command = connection.CreateCommand(); command.CommandText = sql; return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L); }
    private static async Task<string?> Text(SqliteConnection connection, string sql) { await using var command = connection.CreateCommand(); command.CommandText = sql; return (await command.ExecuteScalarAsync())?.ToString(); }
    private static async Task Execute(SqliteConnection connection, string sql, params (string, object?)[] values) { await using var command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value); await command.ExecuteNonQueryAsync(); }
    private static string Normalize(string path) => Path.GetFullPath(path).Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
}

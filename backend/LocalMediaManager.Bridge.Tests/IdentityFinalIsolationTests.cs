using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class IdentityFinalIsolationTests
{
    [Fact]
    public async Task F_DuplicateMediaFileDeletionPreservesMovieData()
    {
        await using TestDb db = await TestDb.CreateAsync();
        string keep = Path.Combine(db.Root, "organized.mp4");
        string remove = Path.Combine(db.Root, "duplicate.mp4");
        await File.WriteAllBytesAsync(keep, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(remove, [5, 6, 7, 8]);
        await db.ExecuteAsync("""
            INSERT INTO Movies(Id,Code,Title,Description,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-454','Fixture','Metadata',0,1,'complete','Test',$at,$at);
            INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,FileHash,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt,RenamedByLmm,ManagedFileName) VALUES(1,1,$keep,$keep,'organized.mp4','.mp4',4,'sample-v1:keep','Video','Local',1,'Present',$at,$at,1,'organized.mp4'),(2,1,$remove,$remove,'duplicate.mp4','.mp4',4,'sample-v1:remove','Video','Local',0,'Present',$at,$at,0,NULL);
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,1,5,1,$at);
            INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'Actor','actor','Test',$at,$at);
            INSERT INTO MovieActors(MovieId,ActorId) VALUES(1,1);
            INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(1,'Tag','tag','User',$at,$at);
            INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at);
            INSERT INTO Images(Id,MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,1,'Poster',$poster,$at,$at);
            """, ("$keep", keep), ("$remove", remove), ("$poster", Path.Combine(db.Root, "poster.jpg")), ("$at", TestDb.Now));

        var ratings = new RatingHistoryService(db.Database);
        var writer = new ProductWriter(db.Database, ratings);
        var logs = new TaskLogService(db.Database);
        var service = new SafeDeleteWorkflowService(db.Database, writer, logs, ratings);
        SafeDeletePreview preview = await service.PreviewAsync(new([1], "media", true, true));
        SafeDeleteLaunchResult launch = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "media", true, true), new SafeDeleteExecuteCommand(preview.ConfirmationToken, true));
        await service.StartAsync(CancellationToken.None);
        await db.WaitForTaskAsync(launch.TaskId);
        await service.StopAsync(CancellationToken.None);

        await using SqliteConnection verify = await db.OpenAsync();
        Assert.False(File.Exists(remove));
        Assert.True(File.Exists(keep));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM Movies"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM MediaFiles"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(5, await db.ScalarAsync(verify, "SELECT UserRating FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM Images WHERE MovieId=1"));
    }

    [Fact]
    public async Task G_LastMediaFileDeletionRetainsMovieAndReimportReattachesIt()
    {
        await using TestDb db = await TestDb.CreateAsync();
        string mediaRoot = Path.Combine(db.Root, "media"); Directory.CreateDirectory(mediaRoot);
        string path = Path.Combine(mediaRoot, "SONE-454.mp4"); await File.WriteAllBytesAsync(path, [1, 2, 3, 4]);
        await db.ExecuteAsync("""
            INSERT INTO Movies(Id,Code,Title,Description,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-454','Fixture','Metadata',0,1,'complete','Test',$at,$at);
            INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,FileHash,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,$path,$path,'SONE-454.mp4','.mp4',4,'sample-v1:last','Video','Local',1,'Present',$at,$at);
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,1,5,1,$at);
            INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(1,'KeepTag','keeptag','User',$at,$at);
            INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at);
            """, ("$path", path), ("$at", TestDb.Now));
        var ratings = new RatingHistoryService(db.Database);
        var writer = new ProductWriter(db.Database, ratings);
        var service = new SafeDeleteWorkflowService(db.Database, writer, new TaskLogService(db.Database), ratings);
        SafeDeletePreview preview = await service.PreviewAsync(new([1], "media", true, true));
        SafeDeleteLaunchResult launch = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "media", true, true), new SafeDeleteExecuteCommand(preview.ConfirmationToken, true));
        await service.StartAsync(CancellationToken.None); await db.WaitForTaskAsync(launch.TaskId); await service.StopAsync(CancellationToken.None);
        await using (SqliteConnection afterDelete = await db.OpenAsync())
        {
            Assert.False(File.Exists(path));
            Assert.Equal(1, await db.ScalarAsync(afterDelete, "SELECT COUNT(*) FROM Movies"));
            Assert.Equal(1, await db.ScalarAsync(afterDelete, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1 AND ExistsState='Missing'"));
            Assert.Equal(1, await db.ScalarAsync(afterDelete, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
            Assert.Equal(5, await db.ScalarAsync(afterDelete, "SELECT UserRating FROM UserMovieState WHERE MovieId=1"));
            Assert.Equal(1, await db.ScalarAsync(afterDelete, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
        }
        await File.WriteAllBytesAsync(path, [9, 8, 7, 6]);
        var scanner = new LibraryWorkflowService(db.Database);
        LibraryMutationResult library = await scanner.CreateLibraryAsync(new("Reimport", null, true, [new(mediaRoot)], nameof(LibraryType.Standard)));
        ScanLaunchResult scan = await scanner.StartScanAsync(library.Id, new(FullScan: true, AutoSync: false));
        Assert.True(await scanner.RunQueuedScanForTestsAsync(scan.TaskId));
        await using SqliteConnection verify = await db.OpenAsync();
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT COUNT(*) FROM Movies"));
        Assert.True(await db.ScalarAsync(verify, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1 AND ExistsState='Present'") == 1,
            $"Reimport did not reattach: files={await db.TextAsync(verify, "SELECT GROUP_CONCAT(MovieId || ':' || ExistsState || ':' || FilePath) FROM MediaFiles")}; scan={await db.TextAsync(verify, $"SELECT Status || ':' || COALESCE(Stage,'') FROM Tasks WHERE Id={scan.TaskId}")}; error={await db.TextAsync(verify, $"SELECT GROUP_CONCAT(Message, ' | ') FROM TaskLogs WHERE TaskId={scan.TaskId}")}");
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(5, await db.ScalarAsync(verify, "SELECT UserRating FROM UserMovieState WHERE MovieId=1"));
    }

    [Fact]
    public async Task I_RenameTemplateChangePreservesIdentityAndHistory()
    {
        await using TestDb db = await TestDb.CreateAsync();
        string source = Path.Combine(db.Root, "SONE-454.mp4"); await File.WriteAllBytesAsync(source, [1, 2, 3, 4]);
        await db.ExecuteAsync("""
            INSERT INTO Movies(Id,Code,Title,ProviderRating,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-454','Fixture',5,0,1,'complete','Test',$at,$at);
            INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,FileHash,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,$path,$path,'SONE-454.mp4','.mp4',4,'sample-v1:stable','Video','Local',1,'Present',$at,$at);
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,UpdatedAt) VALUES(1,1,5,1,$at);
            """, ("$path", source), ("$at", TestDb.Now));
        var organizer = new FileOrganizerService(db.Database, new TaskLogService(db.Database));
        OrganizerPreview first = await organizer.DryRunAsync(new([1], "{Code} - {Title}", db.Root));
        OrganizerLaunchResult firstLaunch = await organizer.ExecuteConfirmedAsync(first.TaskId, first.ConfirmationToken);
        await organizer.StartAsync(CancellationToken.None); await db.WaitForTaskAsync(firstLaunch.TaskId); await organizer.StopAsync(CancellationToken.None);
        string firstPath = first.Items.Single().DestinationPath;
        OrganizerPreview second = await organizer.DryRunAsync(new([1], "{Code} - {Rating} - {Title}", db.Root));
        OrganizerLaunchResult secondLaunch = await organizer.ExecuteConfirmedAsync(second.TaskId, second.ConfirmationToken);
        await organizer.StartAsync(CancellationToken.None); await db.WaitForTaskAsync(secondLaunch.TaskId); await organizer.StopAsync(CancellationToken.None);
        await using SqliteConnection verify = await db.OpenAsync();
        Assert.False(File.Exists(firstPath)); Assert.True(File.Exists(second.Items.Single().DestinationPath));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT Id FROM Movies LIMIT 1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT Id FROM MediaFiles LIMIT 1"));
        Assert.Equal("sample-v1:stable", await db.TextAsync(verify, "SELECT FileHash FROM MediaFiles WHERE Id=1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT RenamedByLmm FROM MediaFiles WHERE Id=1"));
        Assert.Equal("SONE-454.mp4", await db.TextAsync(verify, "SELECT OriginalFileName FROM MediaFiles WHERE Id=1"));
        Assert.Equal(Path.GetFileName(second.Items.Single().DestinationPath), await db.TextAsync(verify, "SELECT ManagedFileName FROM MediaFiles WHERE Id=1"));
        Assert.Equal(1, await db.ScalarAsync(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(5, await db.ScalarAsync(verify, "SELECT UserRating FROM UserMovieState WHERE MovieId=1"));
    }

    private sealed class TestDb : IAsyncDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "lmm-identity-final", Guid.NewGuid().ToString("N"));
        public string Database => Path.Combine(Root, "test.db");
        public static string Now => DateTimeOffset.UtcNow.ToString("O");
        public static async Task<TestDb> CreateAsync()
        {
            var db = new TestDb(); Directory.CreateDirectory(db.Root);
            await using SqliteConnection connection = await db.OpenAsync();
            string[] files = ["0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0010_DeletedMovieRatings.sql", "0011_RemoveRatingRetentionClearSetting.sql", "0012_MediaStorageSettings.sql", "0013_DirectorMetadata.sql", "0015_LibraryTypesAndLocalMedia.sql", "0019_LibrarySourceAvailability.sql", "0020_MediaFileIdentity.sql", "0027_TaskHistoryDismissals.sql", "0031_MediaFilePartsAndFolderPaths.sql"];
            foreach (string file in files) { await using SqliteCommand command = connection.CreateCommand(); command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file)); await command.ExecuteNonQueryAsync(); }
            return db;
        }
        public async Task<SqliteConnection> OpenAsync() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
        public async Task ExecuteAsync(string sql, params (string Name, object? Value)[] parameters) { await using SqliteConnection connection = await OpenAsync(); await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value); await command.ExecuteNonQueryAsync(); }
        public async Task<long> ScalarAsync(SqliteConnection connection, string sql) { await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0); }
        public async Task<string?> TextAsync(SqliteConnection connection, string sql) { await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; return (await command.ExecuteScalarAsync())?.ToString(); }
        public async Task WaitForTaskAsync(long taskId) { for (int i = 0; i < 100; i++) { await Task.Delay(40); await using SqliteConnection connection = await OpenAsync(); string? status = await TextAsync(connection, $"SELECT Status FROM Tasks WHERE Id={taskId}"); if (status is "Completed" or "CompletedWithErrors" or "Failed") { Assert.Equal("Completed", status); return; } } throw new TimeoutException($"Task {taskId} did not complete."); }
        public async ValueTask DisposeAsync() { try { Directory.Delete(Root, true); } catch { } await Task.CompletedTask; }
    }
}

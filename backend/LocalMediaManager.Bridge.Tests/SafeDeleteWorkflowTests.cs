using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed partial class SafeDeleteWorkflowTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Environment.GetEnvironmentVariable("LMM_SAFE_DELETE_TEST_PARENT") ?? Path.GetTempPath(), "lmm-safe-delete-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string media = "";
    private string nfo = "";
    private ProductWriter writer = null!;
    private RatingHistoryService ratings = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        media = Path.Combine(root, "SONE-104-C.mp4");
        nfo = Path.Combine(root, "SONE-104.nfo");
        await File.WriteAllBytesAsync(media, new byte[] { 1, 2, 3, 4 });
        await File.WriteAllTextAsync(nfo, "<movie />");
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0010_DeletedMovieRatings.sql", "0011_RemoveRatingRetentionClearSetting.sql", "0013_DirectorMetadata.sql", "0016_MovieCoverCropSettings.sql", "0017_GeneratedCoverFallback.sql", "0018_MetadataAutoSyncFailureStats.sql", "0026_DeleteProtection.sql", "0027_TaskHistoryDismissals.sql", "0028_OrphanScanSnapshotLifetime.sql" }) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        string at = DateTimeOffset.UtcNow.ToString("O");
        await Execute(connection, "INSERT INTO Movies(Id,Code,Title,NfoPath,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-104-C','Movie',$nfo,0,0,'pending','Test',$at,$at)", ("$nfo", nfo), ("$at", at));
        await Execute(connection, "INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,$path,$path,'SONE-104-C.mp4','.mp4',4,'Video','Test',1,'Present',$at,$at)", ("$path", media), ("$at", at));
        await Execute(connection, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,PlayCount,LastPositionSeconds,UpdatedAt,HasUserRating) VALUES(1,1,4,2,0,$at,1)", ("$at", at));
        ratings = new RatingHistoryService(Database);
        writer = new ProductWriter(Database, ratings);
    }

    [Theory]
    [InlineData("SONE-104", "SONE-104")]
    [InlineData("sone104", "SONE-104")]
    [InlineData("SONE_104", "SONE-104")]
    [InlineData("[SONE-104] title", "SONE-104")]
    [InlineData("SONE-104-C", "SONE-104")]
    [InlineData("SONE-104-4K", "SONE-104")]
    public void MovieCodeNormalizerHandlesCommonForms(string input, string expected) =>
        Assert.Equal(expected, MovieCodeNormalizer.Normalize(input));

    [Fact]
    public async Task RatingHistorySavesBeforeMetadataDeleteAndMediaFileRemains()
    {
        MovieDeletePreview preview = await writer.PreviewDeleteMovieAsync(1);
        await writer.DeleteMovieAsync(1, new(preview.ConfirmationToken));

        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM DeletedMovieRatings WHERE NormalizedMovieCode='SONE-104' AND Rating=4"));
        Assert.True(File.Exists(media));
    }

    [Fact]
    public async Task DeleteMovieCascadesAssociationsWithoutDeletingSharedActorsOrTags()
    {
        await using(var db=await Open()) {
            string at=DateTimeOffset.UtcNow.ToString("O");
            await Execute(db,"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'KEEP-002','Keep',0,0,'pending','Test',$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'Shared Actor','shared actor','Test',$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(1,'Shared Tag','shared tag',$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO Tasks(Id,TaskType,Status,CurrentMovieId,CreatedAt,UpdatedAt) VALUES(1,'Organizer','Completed',1,$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO MovieActors(MovieId,ActorId) VALUES(1,1),(2,1); INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at),(2,1,$at); INSERT INTO MovieCoverCropSettings(MovieId,UpdatedAt) VALUES(1,$at); INSERT INTO GeneratedCoverInfo(MovieId,SourceVideoPath,SourceVideoModifiedTime,GeneratedCoverPath,FramePosition,Score,CreatedAt) VALUES(1,'source','at','generated',0,1,'at'); INSERT INTO MetadataAutoSyncFailureStats(MovieId,CreatedAt,UpdatedAt) VALUES(1,$at,$at); INSERT INTO FileOperationJournal(TaskId,MovieId,MediaFileId,SourcePath,DestinationPath,OperationType,Status,SourceFingerprint,CreatedAt,UpdatedAt) VALUES(1,1,1,'source','destination','Move','Completed','fingerprint','at','at'); INSERT INTO PlayHistory(MovieId,MediaFileId,StartedAt,PositionSeconds,DurationSeconds) VALUES(1,1,'at',0,0)",("$at",at));
        }
        var preview=await writer.PreviewDeleteMovieAsync(1);
        await writer.DeleteMovieAsync(1,new(preview.ConfirmationToken));

        await using var verify=await Open();
        Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Movies WHERE Id=2"));
        Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM MovieActors WHERE MovieId=2 AND ActorId=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Actors WHERE Id=1"));
        Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Tags WHERE Id=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Tasks WHERE Id=1 AND CurrentMovieId IS NULL"));
        Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM FileOperationJournal WHERE MovieId=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM PlayHistory WHERE MovieId IS NULL AND MediaFileId IS NULL"));
        await using var fk=verify.CreateCommand(); fk.CommandText="PRAGMA foreign_key_check";
        await using var fkRows=await fk.ExecuteReaderAsync(); Assert.False(await fkRows.ReadAsync());
    }

    [Fact]
    public async Task RestrictForeignKeyFailureRollsBackMovieDeleteAndPreservesAssociations()
    {
        await using(var db=await Open()) {
            await Execute(db,"CREATE TABLE DeleteExtensionReference(MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE RESTRICT); INSERT INTO DeleteExtensionReference(MovieId) VALUES(1)");
        }
        var preview=await writer.PreviewDeleteMovieAsync(1);
        var error=await Assert.ThrowsAsync<SqliteException>(()=>writer.DeleteMovieAsync(1,new(preview.ConfirmationToken)));
        Assert.Equal(19,error.SqliteErrorCode);
        await using var verify=await Open();
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM UserMovieState WHERE MovieId=1 AND IsFavorite=1 AND UserRating=4"));
        Assert.True(File.Exists(media));
    }

    [Fact]
    public async Task DeleteMediaReportsRestrictingTableAndCanRetryAfterBlockerIsResolved()
    {
        await using(var db=await Open()) await Execute(db,"CREATE TABLE DeleteExtensionReference(MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE RESTRICT); INSERT INTO DeleteExtensionReference(MovieId) VALUES(1)");
        using var service=PermanentService(new NoopPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Failed",await AwaitDelete(task.TaskId));
            await using(var db=await Open()) {
                string result=(await Text(db,"SELECT ResultJson FROM Tasks WHERE Id=$id",("$id",task.TaskId)))!;
                Assert.Contains("DeleteExtensionReference.MovieId",result);
                Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=1 AND TaskId=$id",("$id",task.TaskId)));
            }
            Assert.True(File.Exists(media));
            await using(var db=await Open()) await Execute(db,"DROP TABLE DeleteExtensionReference");
            await service.RetryAsync(task.TaskId);
            Assert.Equal("Completed",await AwaitDelete(task.TaskId));
            await using var verify=await Open();
            Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$id",("$id",task.TaskId)));
            await using var fk=verify.CreateCommand();fk.CommandText="PRAGMA foreign_key_check";
            await using var fkRows=await fk.ExecuteReaderAsync();Assert.False(await fkRows.ReadAsync());
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task LinuxFileIdentityAndTaskReceiptProbeDistinguishesChangedAndStagedFiles()
    {
        if(!OperatingSystem.IsLinux()) return;
        var deleter=new PermanentFileDeletion([],root);
        string changed=Path.Combine(root,"receipt-changed.jpg");
        await File.WriteAllTextAsync(changed,"original");
        var oldIdentity=await deleter.InspectAsync(changed,1,default);
        await File.WriteAllTextAsync(changed,"replacement");
        var current=await deleter.InspectAsync(changed,1,default);
        Assert.NotEqual(oldIdentity.Ticket,current.Ticket);
        var none=await deleter.InspectDeleteStateAsync(changed,oldIdentity.Ticket,301,default);
        Assert.True(none.IsConclusive);Assert.False(none.HasStagedFile);

        string area=Path.Combine(root,".lmm-delete-task-301");Directory.CreateDirectory(area);
        string operation=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"301|{changed}|{oldIdentity.Ticket}"))).ToLowerInvariant();
        string hidden=".lmm-delete-"+operation;
        await File.WriteAllTextAsync(Path.Combine(area,hidden),"original bytes retained");
        await File.WriteAllTextAsync(Path.Combine(area,hidden+".state"),"staged");
        var staged=await deleter.InspectDeleteStateAsync(changed,oldIdentity.Ticket,301,default);
        Assert.True(staged.IsConclusive);Assert.True(staged.HasStagedFile);Assert.Equal("staged",staged.ReceiptState);

        string deletable=Path.Combine(root,"receipt-done.jpg");await File.WriteAllTextAsync(deletable,"delete me");
        var deleteIdentity=await deleter.InspectAsync(deletable,1,default);
        await deleter.DeleteAsync(deletable,deleteIdentity.Ticket,302,1,default);
        Assert.False(File.Exists(deletable));
        var done=await deleter.InspectDeleteStateAsync(deletable,deleteIdentity.Ticket,302,default);
        Assert.True(done.IsConclusive);Assert.False(done.HasStagedFile);Assert.Equal("done",done.ReceiptState);
    }

    [Fact]
    public void MovieDeleteBackupsRetainOnlyNewestTenAndLeaveOtherOperationsUntouched()
    {
        string operationsRoot = Path.Combine(root, "backups", "operations");
        var expected = new List<string>();
        for (int index = 0; index < 12; index++) {
            string directory = Path.Combine(operationsRoot, $"20260823_1200{index:D2}_000");
            Directory.CreateDirectory(directory);
            string path = Path.Combine(directory, "movie-delete-LocalMediaManager.db");
            File.WriteAllText(path, index.ToString());
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc).AddMinutes(index));
            if (index >= 2) expected.Add(path);
        }
        string otherDirectory = Path.Combine(operationsRoot, "other-operation");
        Directory.CreateDirectory(otherDirectory);
        string otherBackup = Path.Combine(otherDirectory, "tag-delete-LocalMediaManager.db");
        File.WriteAllText(otherBackup, "keep");

        ProductWriter.PruneOperationBackups(operationsRoot, "movie-delete", 10);

        string[] remaining = Directory.EnumerateFiles(operationsRoot, "movie-delete-LocalMediaManager.db", SearchOption.AllDirectories).ToArray();
        Assert.Equal(10, remaining.Length);
        Assert.All(expected, path => Assert.Contains(path, remaining));
        Assert.True(File.Exists(otherBackup));
    }

    [Fact]
    public async Task SharedBatchBackupCanBeReusedForMultipleMovieDeletes()
    {
        await using (SqliteConnection connection = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(connection, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'TEST-002','Second',0,0,'pending','Test',$at,$at)", ("$at", at));
        }
        string backupPath = await writer.CreateMovieDeleteBackupAsync();
        MovieDeletePreview first = await writer.PreviewDeleteMovieAsync(1);
        MovieDeletePreview second = await writer.PreviewDeleteMovieAsync(2);

        await writer.DeleteMovieAsync(1, new(first.ConfirmationToken), backupPath);
        await writer.DeleteMovieAsync(2, new(second.ConfirmationToken), backupPath);

        string operationsRoot = Path.Combine(root, "backups", "operations");
        Assert.Single(Directory.EnumerateFiles(operationsRoot, "movie-delete-LocalMediaManager.db", SearchOption.AllDirectories));
        Assert.True(File.Exists(backupPath));
    }

    [Fact]
    public async Task SafeDeletePlanIncludesNfoButExcludesOtherMovieResources()
    {
        string other = Path.Combine(root, "OTHER-001.jpg");
        await File.WriteAllBytesAsync(other, new byte[] { 9 });
        await using (SqliteConnection connection = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(connection, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'OTHER-001','Other',0,0,'pending','Test',$at,$at)", ("$at", at));
            await Execute(connection, "INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(2,'Poster',$path,$at,$at)", ("$path", other), ("$at", at));
        }
        var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), ratings);

        SafeDeletePreview preview = await service.PreviewAsync(new([1], "media"));

        Assert.Contains(preview.Items[0].Files, file => file.Kind == "NFO" && file.Path == nfo && file.WillDelete);
        Assert.DoesNotContain(preview.Items[0].Files, file => file.Path == other);
    }

    [Fact]
    public async Task DeletePerformanceDiagnosticsDoNotChangeDeletePlan()
    {
        var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), ratings);
        SafeDeletePreview preview = await service.PreviewAsync(new([1], "media"));

        Assert.Equal(1, preview.MovieCount);
        Assert.Contains(preview.Items[0].Files, file => file.Path == media && file.WillDelete);
        Assert.True(preview.FileCheckMs >= 0);
        Assert.True(preview.MovieQueryMs >= 0);
        Assert.True(preview.MediaFileQueryMs >= 0);
        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task ExecuteReturnsAfterCreatingTaskWithoutRunningDeleteWorkflow()
    {
        var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), ratings);
        SafeDeletePreview preview = await service.PreviewAsync(new([1], "media"));

        SafeDeleteLaunchResult result = await service.ExecuteAsync(
            new SafeDeletePreviewCommand([1], "media"),
            new SafeDeleteExecuteCommand(preview.ConfirmationToken, ConfirmOriginalMedia: true));

        Assert.Equal("Pending", result.Status);
        Assert.True(result.TaskId > 0);
        Assert.True(File.Exists(media));
        Assert.True(File.Exists(nfo));
        await using SqliteConnection verify = await Open();
        Assert.Equal("Pending", await Text(verify, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", result.TaskId)));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1"));
    }

    [Fact]
    public async Task UnsupportedMediaDeleteIsRejectedBeforeTaskOrDataChanges()
    {
        var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), ratings, () => false);

        PlatformNotSupportedException error = await Assert.ThrowsAsync<PlatformNotSupportedException>(
            () => service.PreviewAsync(new([1], "media")));
        await Assert.ThrowsAsync<PlatformNotSupportedException>(() => service.ExecuteAsync(
            new SafeDeletePreviewCommand([1], "media"), new SafeDeleteExecuteCommand("any", ConfirmOriginalMedia: true)));

        Assert.Contains("不支持", error.Message);
        Assert.Contains("从资料库移除", error.Message);
        Assert.True(File.Exists(media));
        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
    }

    [Fact]
    public async Task MetadataRemovalCompletesWithoutRecycleBinAndPreservesPhysicalFiles()
    {
        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), ratings, () => false);
        SafeDeletePreview preview = await service.PreviewAsync(new([1], "metadata"));
        SafeDeleteLaunchResult launch = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "metadata"), new SafeDeleteExecuteCommand(preview.ConfirmationToken));
        await service.StartAsync(CancellationToken.None);
        try {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            string? status;
            do {
                await Task.Delay(50, timeout.Token);
                await using SqliteConnection db = await Open();
                status = await Text(db, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", launch.TaskId));
            } while (status is "Pending" or "Running");
            Assert.Equal("Completed", status);
            await using SqliteConnection verify = await Open();
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1"));
            Assert.True(File.Exists(media));
            Assert.True(File.Exists(nfo));
        } finally { await service.StopAsync(CancellationToken.None); }
    }

    [Fact]
    public async Task ScanImportRestoresByNormalizedCodeAndDoesNotOverwriteExistingRating()
    {
        await ratings.RememberExplicitRatingAsync(1, 4);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteConnection connection = await Open();
        await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync();
        await Execute(connection, tx, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'sone104','New',0,0,'pending','Test',$at,$at)", ("$at", at));

        bool restored = await RatingHistoryService.RestoreForImportedMovieAsync(connection, tx, 3, "sone104", at);
        await tx.CommitAsync();

        Assert.True(restored);
        Assert.Equal(4, await Scalar(connection, "SELECT UserRating FROM UserMovieState WHERE MovieId=3"));
    }

    [Fact]
    public async Task ScanImportDoesNotRestoreWhenCurrentMovieAlreadyHasRating()
    {
        await ratings.RememberExplicitRatingAsync(1, 4);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteConnection connection = await Open();
        await using SqliteTransaction tx = (SqliteTransaction)await connection.BeginTransactionAsync();
        await Execute(connection, tx, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'SONE-104','New',0,0,'pending','Test',$at,$at)", ("$at", at));
        await Execute(connection, tx, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,PlayCount,LastPositionSeconds,UpdatedAt,HasUserRating) VALUES(3,0,2,0,0,$at,1)", ("$at", at));

        bool restored = await RatingHistoryService.RestoreForImportedMovieAsync(connection, tx, 3, "SONE-104", at);
        await tx.CommitAsync();

        Assert.False(restored);
        Assert.Equal(2, await Scalar(connection, "SELECT UserRating FROM UserMovieState WHERE MovieId=3"));
    }

    [Fact]
    public async Task RatingHistorySettingCanDisableSaveAndRestore()
    {
        await ratings.SaveSettingsAsync(new(false));
        await ratings.RememberExplicitRatingAsync(1, 5);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using SqliteConnection verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeletedMovieRatings WHERE Rating=5"));
        await Execute(verify, "INSERT INTO DeletedMovieRatings(NormalizedMovieCode,Rating,UpdatedAt) VALUES('SONE-104',5,$at)", ("$at", at));
        await using SqliteTransaction tx = (SqliteTransaction)await verify.BeginTransactionAsync();
        await Execute(verify, tx, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'SONE-104','New',0,0,'pending','Test',$at,$at)", ("$at", at));

        bool restored = await RatingHistoryService.RestoreForImportedMovieAsync(verify, tx, 3, "SONE-104", at);
        await tx.CommitAsync();

        Assert.False(restored);
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM UserMovieState WHERE MovieId=3"));
    }

    [Fact]
    public async Task ClearingCurrentRatingDoesNotDeleteRetainedRating()
    {
        await ratings.RememberExplicitRatingAsync(1, 4);

        await writer.SetUserStateAsync(1, new(null, null, true));

        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM DeletedMovieRatings WHERE NormalizedMovieCode='SONE-104' AND Rating=4"));
        Assert.Equal(0, await Scalar(verify, "SELECT COALESCE(HasUserRating,0) FROM UserMovieState WHERE MovieId=1"));
    }

    [Fact]
    public async Task RemovedClearSettingKeyIsNotCreatedByMigration()
    {
        await using SqliteConnection verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM AppSettings WHERE Key='ratingHistory.deleteOnClear'"));
    }

    [Fact]
    public void FfmpegLocatorUsesBundledBeforeConfiguredPath()
    {
        string bundled = Path.Combine(root, "plugins", "ffmpeg", "ffmpeg.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(bundled)!);
        File.WriteAllText(bundled, "");
        var locator = new FfmpegLocator(Database, root);

        FfmpegLookupResult result = locator.Locate();

        Assert.True(result.Found);
        Assert.Equal("插件目录", result.Source);
        Assert.Equal(bundled, result.Path);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PermanentFilesCompleteBeforeDatabaseRemoval(bool multiple)
    {
        var deletion = new TestPermanentFiles();
        string poster = Path.Combine(root, "exclusive.jpg");
        await File.WriteAllTextAsync(poster, "poster");
        await using (var db = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(db, "INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,'Poster',$p,$at,$at)", ("$p",poster),("$at",at));
            if (multiple) {
                string second = Path.Combine(root, "part2.mp4"); File.WriteAllText(second,"part2");
                await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,$p,$p,'part2.mp4','.mp4',5,'Video','Test',0,'Present',$at,$at)", ("$p",second),("$at",at));
            }
        }
        using var service = PermanentService(deletion);
        var preview = await service.PreviewAsync(new([1], "permanent"));
        Assert.True(preview.DeletesOriginalMedia);
        Assert.Equal(multiple ? 2 : 1, preview.Items[0].Files.Count(f=>f.Kind=="Video"));
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitDelete(task.TaskId));
            await using var db = await Open();
            Assert.Equal(0, await Scalar(db,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.All(preview.Items[0].Files.Where(f=>f.WillDelete), f=>Assert.False(File.Exists(f.Path)));
            Assert.True(File.Exists(nfo)); Assert.True(File.Exists(poster));
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM RetainedResources WHERE Path=$p",("$p",poster)));
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM RetainedResources WHERE Path=$p",("$p",nfo)));
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM RetainedResources WHERE Kind='Metadata'"));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task PermanentBatchPreviewCountsAllVideosAndDeletesOnlySelectedMovies()
    {
        string second = Path.Combine(root, "part2.mp4");
        await File.WriteAllBytesAsync(second, [5, 6, 7]);
        string sharedPoster = Path.Combine(root, "shared-poster.jpg");
        string unselectedVideo = Path.Combine(root, "unselected.mp4");
        await File.WriteAllTextAsync(sharedPoster, "shared image");
        await File.WriteAllBytesAsync(unselectedVideo, [8, 9]);
        await using (var db = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,$p,$p,'part2.mp4','.mp4',3,'Video','Test',0,'Present',$at,$at)", ("$p", second), ("$at", at));
            for (int id = 2; id <= 33; id++) {
                string path = Path.Combine(root, $"batch-{id}.mp4");
                await File.WriteAllBytesAsync(path, [1, 2, 3]);
                await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES($id,$code,$code,0,0,'pending','Test',$at,$at)", ("$id", id), ("$code", $"BATCH-{id}"), ("$at", at));
                await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES($id,$p,$p,$name,'.mp4',3,'Video','Test',1,'Present',$at,$at)", ("$id", id), ("$p", path), ("$name", Path.GetFileName(path)), ("$at", at));
            }
            await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(34,'KEEP','Keep',0,0,'pending','Test',$at,$at)", ("$at", at));
            await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(34,$p,$p,'unselected.mp4','.mp4',2,'Video','Test',1,'Present',$at,$at)", ("$p", unselectedVideo), ("$at", at));
            await Execute(db, "INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,'Poster',$p,$at,$at),(34,'Poster',$p,$at,$at)", ("$p", sharedPoster), ("$at", at));
        }

        using var service = PermanentService(new TestPermanentFiles());
        var ids = Enumerable.Range(1, 33).Select(id => (long)id).ToArray();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var preview = await service.PreviewAsync(new(ids, "permanent"));
        long previewMs = timer.ElapsedMilliseconds;
        var videos = preview.Items.SelectMany(item => item.Files).Where(file => file.Kind == "Video" && file.WillDelete && file.Exists).ToArray();
        Assert.Equal(33, preview.MovieCount);
        Assert.Equal(34, videos.Select(file => file.Path).Distinct().Count());
        Assert.All(preview.Items.SelectMany(item => item.Files).Where(file => file.Kind != "Video"), file => Assert.False(file.WillDelete));

        timer.Restart();
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand(ids, "permanent"),
            new SafeDeleteExecuteCommand(preview.ConfirmationToken, true, 33, true));
        long enqueueMs = timer.ElapsedMilliseconds;
        Assert.Equal(33, task.TotalItems);
        await using (var verify = await Open()) {
            Assert.Equal(34, await Scalar(verify, "SELECT COUNT(*) FROM Movies"));
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia' AND Status='Pending'"));
        }
        Assert.All(videos, file => Assert.True(File.Exists(file.Path)));
        timer.Restart();
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitDelete(task.TaskId));
            long executionMs = timer.ElapsedMilliseconds;
            Assert.All(videos, file => Assert.False(File.Exists(file.Path)));
            Assert.True(File.Exists(unselectedVideo));
            Assert.True(File.Exists(sharedPoster));
            Assert.True(File.Exists(nfo));
            await using (var verify = await Open()) {
                Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=34"));
                Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id<=33"));
                Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MediaFiles"));
                Assert.Equal(33, await Scalar(verify, "SELECT COUNT(*) FROM RetainedResources WHERE Kind='Metadata'"));
                Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM RetainedResources WHERE Path=$p", ("$p", sharedPoster)));
                Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections"));
                var result = System.Text.Json.JsonSerializer.Deserialize<SafeDeleteTaskResult>((await Text(verify, "SELECT ResultJson FROM Tasks WHERE Id=$id", ("$id", task.TaskId)))!);
                Assert.NotNull(result);
                Assert.Equal(33, result.Success);
                Assert.Equal(0, result.Failed);
                Assert.Equal(33, result.Items.Count);
            }
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));
            await using var scanned = await Open();
            Assert.Equal("Referenced", await Text(scanned, "SELECT s.Classification FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=$task AND r.Path=$p", ("$task", scan.TaskId), ("$p", sharedPoster)));
            Assert.Equal("Confirmed", await Text(scanned, "SELECT s.Classification FROM OrphanResourceScanItems s JOIN RetainedResources r ON r.Id=s.ResourceId WHERE s.ScanTaskId=$task AND r.Path=$p", ("$task", scan.TaskId), ("$p", nfo)));
            Console.WriteLine($"DELETE_BATCH_33_PREVIEW_MS={previewMs}; DELETE_BATCH_33_ENQUEUE_MS={enqueueMs}; DELETE_BATCH_33_EXECUTION_MS={executionMs}; VIDEO_FILES={videos.Length}");
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task PermanentPreviewRejectsVideoReferencedByAnotherMovie()
    {
        await using (var db = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'OTHER','Other',0,0,'pending','Test',$at,$at)", ("$at", at));
            await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(2,$p,$p,'shared.mp4','.mp4',4,'Video','Test',1,'Present',$at,$at)", ("$p", media), ("$at", at));
        }
        using var service = PermanentService(new TestPermanentFiles());
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewAsync(new([1], "permanent")));
        Assert.Contains("引用", error.Message);
        Assert.True(File.Exists(media));
        await using var verify = await Open();
        Assert.Equal(2, await Scalar(verify, "SELECT COUNT(*) FROM Movies"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
    }

    [Fact]
    public async Task PermanentPartialFailureKeepsDbAndRetriesSameTask()
    {
        string second=Path.Combine(root,"part2.mp4");
        await File.WriteAllTextAsync(second,"test second video");
        await using(var db=await Open()) await Execute(db,"INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,$p,$p,'part2.mp4','.mp4',17,'Video','Test',0,'Present','at','at')",("$p",second));
        var deletion = new TestPermanentFiles { FailPath = second };
        using var service = PermanentService(deletion);
        var preview = await service.PreviewAsync(new([1], "permanent"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken)));
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await Assert.ThrowsAnyAsync<Exception>(()=>service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true)));
        await service.StartAsync(default);
        try {
            Assert.Equal("Failed", await AwaitDelete(task.TaskId));
            await using (var db=await Open()) {
                Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Contains("DeleteFailed",(await Text(db,"SELECT ResultJson FROM Tasks WHERE Id=$id",("$id",task.TaskId)))!);
            }
            Assert.False(File.Exists(media)); Assert.True(File.Exists(nfo));
            deletion.FailPath=null;
            await service.RetryAsync(task.TaskId);
            Assert.Equal("Completed",await AwaitDelete(task.TaskId));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task PermanentSharedImageRetainedAndLateSharedVideoRefused()
    {
        await using (var db=await Open()) {
            string at=DateTimeOffset.UtcNow.ToString("O");
            await Execute(db,"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'OTHER','Other',0,0,'pending','Test',$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,'Poster',$p,$at,$at),(2,'Poster',$p,$at,$at)",("$p",nfo),("$at",at));
        }
        using var service=PermanentService(new TestPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        Assert.Contains(preview.Items[0].Files,f=>f.Path==nfo && !f.WillDelete);
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await using(var db=await Open()) {
            string at=DateTimeOffset.UtcNow.ToString("O");
            await Execute(db,"INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(2,$p,$p,'shared.mp4','.mp4',4,'Video','Test',1,'Present',$at,$at)",("$p",media),("$at",at));
        }
        await service.StartAsync(default);
        try { Assert.Equal("Failed",await AwaitDelete(task.TaskId)); Assert.True(File.Exists(media)); Assert.True(File.Exists(nfo)); }
        finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task PermanentDeletionLeavesOtherMoviesSharedImagesUntouched()
    {
        await using(var db=await Open()) {
            string at=DateTimeOffset.UtcNow.ToString("O");
            await Execute(db,"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'OTHER','Other',0,0,'pending','Test',$at,$at)",("$at",at));
            await Execute(db,"INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,'Poster',$p,$at,$at),(2,'Poster',$p,$at,$at)",("$p",nfo),("$at",at));
        }
        using var service=PermanentService(new TestPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(task.TaskId));
            Assert.True(File.Exists(nfo)); Assert.False(File.Exists(media));
            await using var db=await Open();
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Images WHERE MovieId=2"));
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Movies WHERE Id=2"));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task PermanentDeletionRetainsAuthoritativeThumbnailRegisteredAfterPreview()
    {

        using var service=PermanentService(new TestPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await using(var db=await Open()) await Execute(db,"INSERT INTO ImageCacheEntries(MovieId,SourceImagePath,CachePath,CacheKind,Width,Height,FileSize,CreatedAt,LastAccessedAt) VALUES(1,$p,$p,'Test',1,1,1,'test','test')",("$p",Path.Combine(root,"new.jpg")));
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(task.TaskId));Assert.False(File.Exists(media));Assert.True(File.Exists(nfo));
            await using var db=await Open();
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM RetainedResources WHERE Path=$p",("$p",Path.Combine(root,"new.jpg"))));
        }
        finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task UnconfiguredPermanentExecutorCannotQueueDeletion()
    {
        using var service=new SafeDeleteWorkflowService(Database,writer,new TaskLogService(Database),ratings);
        await Assert.ThrowsAsync<PlatformNotSupportedException>(()=>service.PreviewAsync(new([1],"permanent")));
        Assert.True(File.Exists(media));
        await using var db=await Open();
        Assert.Equal(0,await Scalar(db,"SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
        Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task BorrowedDeletionTransactionIsNotCommittedByWriter()
    {
        string backup=await writer.CreateMovieDeleteBackupAsync();
        var preview=await writer.PreviewDeleteMovieAsync(1);
        await using(var db=await Open()) {
            await using var tx=db.BeginTransaction();
            await writer.DeleteMovieAsync(1,new(preview.ConfirmationToken),backup,null,db,tx);
            await tx.RollbackAsync();
        }
        await using var verify=await Open();
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task OldDeleteTaskForMissingMovieKeepsFilesAndRecordsFailure()
    {
        using var service = PermanentService(new TestPermanentFiles());
        var preview = await service.PreviewAsync(new([1], "permanent"));
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        var databasePreview = await writer.PreviewDeleteMovieAsync(1);
        await writer.DeleteMovieAsync(1, new(databasePreview.ConfirmationToken));
        await service.StartAsync(default);
        try {
            Assert.Equal("Failed", await AwaitDelete(task.TaskId));
            Assert.True(File.Exists(media));
            await using var db = await Open();
            Assert.Equal(1, await Scalar(db, "SELECT CompletedItems FROM Tasks WHERE Id=$id", ("$id", task.TaskId)));
            Assert.Contains("影片记录已不存在", await Text(db, "SELECT ErrorMessage FROM Tasks WHERE Id=$id", ("$id", task.TaskId)));
            Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM DeleteProtections"));
            Assert.Equal(1, await Scalar(db, "SELECT json_extract(ResultJson,'$.Failed') FROM Tasks WHERE Id=$id", ("$id", task.TaskId)));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task FailureReceiptForMissingMoviePreservesOriginalError()
    {
        using var service = PermanentService(new TestPermanentFiles());
        var preview = await service.PreviewAsync(new([1], "permanent"));
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        var databasePreview = await writer.PreviewDeleteMovieAsync(1);
        await writer.DeleteMovieAsync(1, new(databasePreview.ConfirmationToken));
        var receipt = new SafeDeleteMovieResult(1, "SONE-104-C", "DeleteFailed", "original identity failure", [], null);
        var method = typeof(SafeDeleteWorkflowService).GetMethod("SaveMovieReceiptAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        await (Task)method.Invoke(service, [task.TaskId, receipt, CancellationToken.None, null, null])!;
        await using var db = await Open();
        Assert.Contains("original identity failure", await Text(db, "SELECT ResultJson FROM Tasks WHERE Id=$id", ("$id", task.TaskId)));
        Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM Tasks WHERE Id=$id AND CurrentMovieId IS NOT NULL", ("$id", task.TaskId)));
    }

    [Fact]
    public async Task CommittedDeleteReceiptSurvivesInterruptionBeforeProgressUpdate()
    {
        using var service=PermanentService(new TestPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        var method=typeof(SafeDeleteWorkflowService).GetMethod("DeletePermanentAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
        var outcome=await (Task<SafeDeleteMovieResult>)method.Invoke(service,[task.TaskId,preview.Items[0],true,null,null,CancellationToken.None])!;
        Assert.Equal("Success",outcome.Status);
        // The progress callback never ran; restart recovery must still skip it.
        await service.StartAsync(default);
        try { Assert.Equal("Completed",await AwaitDelete(task.TaskId)); }
        finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task SlowPermanentFileOperationReleasesWriterAndFencesTarget()
    {
        await using(var db=await Open()) {
            await Execute(db,"PRAGMA journal_mode=WAL");
            await Execute(db,"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'OTHER','Other',0,0,'pending','Test','at','at')");
        }
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var files=new TestPermanentFiles { Entered=entered, Release=release };
        using var service=PermanentService(files);
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var task=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await service.StartAsync(default);
        try {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var other=await Open();
            await using var write=other.CreateCommand();
            // Only this isolated contention probe has a one-second budget.
            write.CommandTimeout=1;
            write.CommandText="UPDATE Movies SET UpdatedAt=UpdatedAt WHERE Id=2";
            var elapsed=System.Diagnostics.Stopwatch.StartNew();
            Assert.Equal(1,await Task.Run(()=>write.ExecuteNonQuery()));
            Assert.True(elapsed.ElapsedMilliseconds<800);
            Console.WriteLine($"Controlled file wait: unrelated writer completed in {elapsed.ElapsedMilliseconds}ms without Error 5.");
            var error=await Assert.ThrowsAsync<SqliteException>(()=>Execute(other,"INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(2,'Poster',$p,'at','at')",("$p",media)));
            Assert.Equal(19,error.SqliteErrorCode);
            await Assert.ThrowsAnyAsync<IOException>(()=>MediaMutationGuard.EnterAsync(Database,2,[media],default));
            await Assert.ThrowsAsync<SqliteException>(()=>Execute(other,"DELETE FROM Tasks WHERE Id=$id",("$id",task.TaskId)));
            release.TrySetResult();
            Assert.Equal("Completed",await AwaitDelete(task.TaskId));
            await write.ExecuteNonQueryAsync();
        } finally { release.TrySetResult(); await service.StopAsync(default); }
    }

    private SafeDeleteWorkflowService PermanentService(IPermanentFileDeletion deletion)=>new(Database,writer,new TaskLogService(Database),ratings,permanentFiles:deletion,orphanImageRoot:root);
    private async Task<string?> AwaitDelete(long id)
    {
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while(true) { await Task.Delay(30,timeout.Token); await using var db=await Open(); var status=await Text(db,"SELECT Status FROM Tasks WHERE Id=$id",("$id",id)); if(status is not ("Pending" or "Running")) return status; }
    }
    private sealed class TestPermanentFiles:IPermanentFileDeletion
    {
        public string? FailPath;
        public TaskCompletionSource? Entered, Release;
        public int DelayMs;
        private readonly HashSet<string> done=[];
        public Task<PermanentFileIdentity> InspectAsync(string path,long movieId,CancellationToken token)=>Task.FromResult(new PermanentFileIdentity(File.Exists(path)?path:"missing",File.Exists(path)?new FileInfo(path).Length:0));
        public async Task DeleteAsync(string path,string ticket,long taskId,long movieId,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if(Entered is not null) { Entered.TrySetResult(); await Release!.Task.WaitAsync(token); }
            if(DelayMs>0) await Task.Delay(DelayMs,token);
            if(path==FailPath) throw new UnauthorizedAccessException("isolated permission denied");
            if(done.Add(path)) File.Delete(path);
        }
    }

    private sealed class NoopPermanentFiles:IPermanentFileDeletion
    {
        public Task<PermanentFileIdentity> InspectAsync(string path,long movieId,CancellationToken token)=>Task.FromResult(new PermanentFileIdentity(File.Exists(path)?path:"missing",File.Exists(path)?new FileInfo(path).Length:0));
        public Task DeleteAsync(string path,string ticket,long taskId,long movieId,CancellationToken token)=>Task.CompletedTask;
    }

    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } return Task.CompletedTask; }
    private async Task<SqliteConnection> Open() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static async Task<long> Scalar(SqliteConnection connection, string sql, params (string, object?)[] values) { await using var command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value); return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L); }
    private static async Task<string?> Text(SqliteConnection connection, string sql, params (string, object?)[] values) { await using var command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value); return (await command.ExecuteScalarAsync())?.ToString(); }
    private static async Task Execute(SqliteConnection connection, string sql, params (string, object?)[] values) { await using var command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value); await command.ExecuteNonQueryAsync(); }
    private static async Task Execute(SqliteConnection connection, SqliteTransaction transaction, string sql, params (string, object?)[] values) { await using var command = connection.CreateCommand(); command.Transaction = transaction; command.CommandText = sql; foreach ((string name, object? value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value); await command.ExecuteNonQueryAsync(); }
}

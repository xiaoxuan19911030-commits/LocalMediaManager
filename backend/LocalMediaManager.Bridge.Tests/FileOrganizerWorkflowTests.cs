using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class FileOrganizerWorkflowTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-organizer-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string Source => Path.Combine(root, "source", "old-name.mp4");
    private string Destination => Path.Combine(root, "organized");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Source)!);
        Directory.CreateDirectory(Destination);
        await File.WriteAllBytesAsync(Source, [1, 2, 3, 4, 5]);
        await using var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0013_DirectorMetadata.sql", "0020_MediaFileIdentity.sql" }) {
            await using var command=connection.CreateCommand();command.CommandText=await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory,"migrations",file));await command.ExecuteNonQueryAsync();
        }
        string at=DateTimeOffset.UtcNow.ToString("O");
        await Execute(connection,"INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'ORG-001','Organizer title','2026-07-16',0,0,'pending','Test',$at,$at)",( "$at",at));
        await Execute(connection,"INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,$path,$normalized,'old-name.mp4','.mp4',5,'Video','Local',1,'Present',0,$at,$at)",( "$path",Source),("$normalized",Normalize(Source)),("$at",at));
    }

    [Fact]
    public async Task DryRunDoesNotMoveAndConfirmedTaskUpdatesFileAndDatabase()
    {
        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code} - {Title}", Destination));

        Assert.True(File.Exists(Source)); Assert.False(File.Exists(preview.Items[0].DestinationPath));
        Assert.Equal("PreviewReady", preview.Status); Assert.Equal(1, preview.ValidItems);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelAsync(preview.TaskId));
        Assert.Equal("PreviewReady", (await service.PreviewAsync(preview.TaskId)).Status);

        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.StartAsync(CancellationToken.None);
        string? status=null;
        for(int attempt=0;attempt<50&&status!="Completed";attempt++){await Task.Delay(50);await using SqliteConnection check=await Open();status=await Text(check,$"SELECT Status FROM Tasks WHERE Id={launch.TaskId}");}
        await service.StopAsync(CancellationToken.None);

        string target=preview.Items[0].DestinationPath;
        Assert.Equal("Completed",status);Assert.False(File.Exists(Source));Assert.True(File.Exists(target));
        await using SqliteConnection verify=await Open();
        Assert.Equal(target,await Text(verify,"SELECT FilePath FROM MediaFiles WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify,"SELECT RenamedByLmm FROM MediaFiles WHERE Id=1"));
        Assert.Equal("old-name.mp4", await Text(verify,"SELECT OriginalFileName FROM MediaFiles WHERE Id=1"));
        Assert.Equal(Path.GetFileName(target), await Text(verify,"SELECT ManagedFileName FROM MediaFiles WHERE Id=1"));
        Assert.Equal("DbUpdated",await Text(verify,"SELECT Status FROM FileOperationJournal WHERE TaskId="+preview.TaskId));
        Assert.Equal(1,await Scalar(verify,"SELECT COUNT(*) FROM OperationAudit WHERE OperationType='FileOrganize'"));
    }

    [Fact]
    public async Task ExistingDestinationIsReportedAndNeverOverwritten()
    {
        string target=Path.Combine(Destination,"ORG-001.mp4");await File.WriteAllBytesAsync(target,[9,9,9]);
        var service=new FileOrganizerService(Database,new TaskLogService(Database));

        OrganizerPreview preview=await service.DryRunAsync(new([1],"{Code}",Destination));

        Assert.Equal("NoResult", preview.Status);
        Assert.Equal(1,preview.ConflictItems);Assert.Contains("禁止覆盖",preview.Items[0].Conflict);
        await using (SqliteConnection verify = await Open())
            Assert.Equal("NoResult", await Text(verify, $"SELECT Status FROM Tasks WHERE Id={preview.TaskId}"));
        await Assert.ThrowsAsync<InvalidOperationException>(()=>service.ExecuteConfirmedAsync(preview.TaskId,preview.ConfirmationToken));
        Assert.True(File.Exists(Source));Assert.Equal(new byte[]{9,9,9},await File.ReadAllBytesAsync(target));
    }

    [Fact]
    public async Task SourceChangeAfterPreviewInvalidatesConfirmation()
    {
        var service=new FileOrganizerService(Database,new TaskLogService(Database));
        OrganizerPreview preview=await service.DryRunAsync(new([1],"{Code}",Destination));
        await File.AppendAllTextAsync(Source,"changed");

        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.ExecuteConfirmedAsync(preview.TaskId,preview.ConfirmationToken));

        Assert.True(File.Exists(Source));Assert.False(File.Exists(preview.Items[0].DestinationPath));
    }

    [Fact]
    public async Task StartupRecoveryRestoresFileMovedBeforeDatabaseCommit()
    {
        string target=Path.Combine(Destination,"ORG-001.mp4");
        File.Move(Source,target,false);
        await using(SqliteConnection connection=await Open()){
            string at=DateTimeOffset.UtcNow.ToString("O");
            await Execute(connection,"INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,CreatedAt,UpdatedAt) VALUES(20,'Organizer','Running','MovingFiles',0,1,0,$at,$at)",( "$at",at));
            await Execute(connection,"INSERT INTO FileOperationJournal(TaskId,MovieId,MediaFileId,SourcePath,DestinationPath,OperationType,Status,SourceFingerprint,CreatedAt,UpdatedAt) VALUES(20,1,1,$source,$target,'MoveAndRename','Planned','5:0',$at,$at)",( "$source",Source),("$target",target),("$at",at));
        }
        var service=new FileOrganizerService(Database,new TaskLogService(Database));

        await service.StartAsync(CancellationToken.None);await Task.Delay(150);await service.StopAsync(CancellationToken.None);

        Assert.True(File.Exists(Source));Assert.False(File.Exists(target));
        await using SqliteConnection verify=await Open();
        Assert.Equal("RolledBack",await Text(verify,"SELECT Status FROM FileOperationJournal WHERE TaskId=20"));
        Assert.Equal("Failed",await Text(verify,"SELECT Status FROM Tasks WHERE Id=20"));
        Assert.Equal(Source,await Text(verify,"SELECT FilePath FROM MediaFiles WHERE Id=1"));
    }

    [Fact]
    public async Task LocalMovieWithEmptyVidRemovesExtraSeparators()
    {
        await using (SqliteConnection connection = await Open())
            await Execute(connection, "UPDATE Movies SET Code='',Title='  Local title  ' WHERE Id=1");
        var service = new FileOrganizerService(Database, new TaskLogService(Database));

        OrganizerPreview preview = await service.DryRunAsync(new([1], "{VID}+{Title}", Destination));

        Assert.EndsWith(Path.Combine("organized", "Local title.mp4"), preview.Items.Single().DestinationPath);
    }

    [Fact]
    public async Task CustomInformationSeparatorIsAppliedWithoutChangingExtension()
    {
        var service = new FileOrganizerService(Database, new TaskLogService(Database));

        OrganizerPreview preview = await service.DryRunAsync(new([1], "{VID}+{Title}", Destination, "_", "·", true));

        Assert.EndsWith(Path.Combine("organized", "ORG-001_Organizer title.mp4"), preview.Items.Single().DestinationPath);
    }

    [Fact]
    public async Task CaseOnlyRenameMovesCompanionSubtitlesSafely()
    {
        string srt = Path.Combine(Path.GetDirectoryName(Source)!, "old-name.srt");
        string ass = Path.Combine(Path.GetDirectoryName(Source)!, "old-name.chs.ass");
        await File.WriteAllTextAsync(srt, "1\n00:00:01,000 --> 00:00:02,000\nhi\n");
        await File.WriteAllTextAsync(ass, "[Script Info]");
        await using (SqliteConnection db = await Open())
            await Execute(db, "UPDATE Movies SET Code='OLD-NAME' WHERE Id=1");

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code}", null));
        Assert.Equal("PreviewReady", preview.Status);
        Assert.Equal(1, preview.ValidItems);
        Assert.EndsWith("OLD-NAME.mp4", preview.Items[0].DestinationPath, StringComparison.Ordinal);

        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status != "Completed"; i++) {
            await Task.Delay(50);
            await using SqliteConnection check = await Open();
            status = await Text(check, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}");
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        string dir = Path.GetDirectoryName(Source)!;
        Assert.True(File.Exists(Path.Combine(dir, "OLD-NAME.srt")));
        Assert.True(File.Exists(Path.Combine(dir, "OLD-NAME.chs.ass")));
        Assert.Contains("OLD-NAME.mp4", Directory.GetFiles(dir, "*.mp4").Select(Path.GetFileName)!);
    }

    [Fact]
    public async Task DbFailureRollsBackVideoAndSubtitlesAndSkipsRecoveryRequiredRows()
    {
        string srt = Path.Combine(Path.GetDirectoryName(Source)!, "old-name.srt");
        await File.WriteAllTextAsync(srt, "sub");
        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code}", Destination));
        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);

        await using (SqliteConnection db = await Open()) {
            await Execute(db, "CREATE TRIGGER block_mf_update BEFORE UPDATE ON MediaFiles BEGIN SELECT RAISE(ABORT, 'simulated db failure'); END;");
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(db,
                "INSERT INTO FileOperationJournal(TaskId,MovieId,MediaFileId,SourcePath,DestinationPath,OperationType,Status,SourceFingerprint,CreatedAt,UpdatedAt) VALUES($task,1,1,'Z:\\missing-old.mp4','Z:\\moved-new.mp4','MoveAndRename','RecoveryRequired','0:0',$at,$at)",
                ("$task", preview.TaskId), ("$at", at));
        }

        await service.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using SqliteConnection check = await Open();
            status = await Text(check, $"SELECT Status FROM Tasks WHERE Id={preview.TaskId}");
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("Failed", status);
        Assert.True(File.Exists(Source));
        Assert.True(File.Exists(srt));
        Assert.False(File.Exists(Path.Combine(Destination, "ORG-001.mp4")));
        Assert.False(File.Exists(Path.Combine(Destination, "ORG-001.srt")));

        await using SqliteConnection verify = await Open();
        Assert.Equal("RolledBack", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND MediaFileId=1 AND DestinationPath<>'Z:\\moved-new.mp4'"));
        Assert.Equal("RecoveryRequired", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND DestinationPath='Z:\\moved-new.mp4'"));
    }

    [Fact]
    public async Task DryRunDetectsDuplicateConflictAgainstMixedCaseNormalizedPath()
    {
        Directory.CreateDirectory(Destination);
        string existingTarget = Path.Combine(Destination, "ORG-001.mp4");
        string fullTarget = Path.GetFullPath(existingTarget);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(2,'ORG-002','Conflict Target',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(2,2,$fp,$norm,'ORG-001.mp4','.mp4',8,'Video','Local',1,'Present',$at,$at);
                """, ("$fp", fullTarget), ("$norm", fullTarget.ToLowerInvariant()), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code}", Destination));
        OrganizerItem item = Assert.Single(preview.Items);
        Assert.False(item.Valid);
        Assert.Contains("已有", item.Conflict);
    }

    [Fact]
    public async Task DryRunSkipsMissingSecondaryMediaFilesAndAvoidsPartSuffix()
    {
        string staleSecondary = Path.Combine(Path.GetDirectoryName(Source)!, "old-secondary-missing.mp4");
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,1,$path,$normalized,'old-secondary-missing.mp4','.mp4',5,'Video','Local',0,'Missing',0,$at,$at);
                """, ("$path", staleSecondary), ("$normalized", Normalize(staleSecondary)), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code}", Destination));

        Assert.Equal("PreviewReady", preview.Status);
        Assert.Equal(1, preview.ValidItems);
        Assert.Equal(0, preview.ConflictItems);
        OrganizerItem item = Assert.Single(preview.Items);
        Assert.Equal(1, item.MediaFileId);
        Assert.EndsWith("ORG-001.mp4", item.DestinationPath);
        Assert.DoesNotContain("-part", item.DestinationPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(preview.Warnings, w => w.Contains("已自动忽略 1 条已缺失的历史文件记录"));

        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using SqliteConnection check = await Open();
            status = await Text(check, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}");
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        Assert.True(File.Exists(item.DestinationPath));
    }

    [Fact]
    public async Task ExecuteConfirmedWithSkipConflictsRunsValidItemsAndMarksConflictsSkipped()
    {
        string conflictSource = Path.Combine(Path.GetDirectoryName(Source)!, "conflict-source.mp4");
        await File.WriteAllBytesAsync(conflictSource, [7, 8, 9]);
        string existingTarget = Path.Combine(Destination, "ORG-002.mp4");
        await File.WriteAllBytesAsync(existingTarget, [1, 1, 1]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(2,'ORG-002','Conflict Movie',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,2,$path,$normalized,'conflict-source.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at);
                """, ("$path", conflictSource), ("$normalized", Normalize(conflictSource)), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1, 2], "{Code}", Destination));

        Assert.Equal("PreviewReady", preview.Status);
        Assert.Equal(1, preview.ValidItems);
        Assert.Equal(1, preview.ConflictItems);

        // Default strict mode still rejects unskipped conflicts.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken));

        // Explicit SkipConflicts runs valid item and marks conflicted journal row Skipped.
        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(
            preview.TaskId,
            new OrganizerExecuteCommand(preview.ConfirmationToken, SkipConflicts: true));
        Assert.Equal(1, launch.TotalItems);

        await service.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using SqliteConnection check = await Open();
            status = await Text(check, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}");
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        Assert.True(File.Exists(Path.Combine(Destination, "ORG-001.mp4")));
        Assert.False(File.Exists(Source));
        Assert.True(File.Exists(conflictSource));
        Assert.Equal(new byte[] { 1, 1, 1 }, await File.ReadAllBytesAsync(existingTarget));

        await using SqliteConnection verify = await Open();
        Assert.Equal("DbUpdated", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND MediaFileId=1"));
        Assert.Equal("Skipped", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND MediaFileId=2"));
    }

    [Fact]
    public async Task DryRunSkipsAlreadyRenamedFilesWithoutReportingConflicts()
    {
        string alreadyRenamedPath = Path.Combine(Path.GetDirectoryName(Source)!, "ORG-001.mp4");
        File.Move(Source, alreadyRenamedPath, false);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db,
                "UPDATE MediaFiles SET FilePath=$path,NormalizedPath=$norm,FileName='ORG-001.mp4' WHERE Id=1",
                ("$path", alreadyRenamedPath), ("$norm", Normalize(alreadyRenamedPath)));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview allSkipped = await service.DryRunAsync(new([1], "{Code}", null));
        Assert.Equal("NoResult", allSkipped.Status);
        Assert.Empty(allSkipped.Items);
        Assert.Equal(0, allSkipped.ValidItems);
        Assert.Equal(0, allSkipped.ConflictItems);
        Assert.Equal(1, allSkipped.AlreadyRenamedCount);

        string secondSource = Path.Combine(Path.GetDirectoryName(Source)!, "need-rename.mp4");
        await File.WriteAllBytesAsync(secondSource, [10, 20, 30]);
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(2,'ORG-002','Second Movie',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,2,$path,$normalized,'need-rename.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at);
                """, ("$path", secondSource), ("$normalized", Normalize(secondSource)), ("$at", at));
        }

        OrganizerPreview mixed = await service.DryRunAsync(new([1, 2], "{Code}", null));
        Assert.Equal("PreviewReady", mixed.Status);
        Assert.Equal(1, mixed.ValidItems);
        Assert.Equal(0, mixed.ConflictItems);
        Assert.Equal(1, mixed.AlreadyRenamedCount);
        OrganizerItem remaining = Assert.Single(mixed.Items);
        Assert.Equal(2, remaining.MovieId);
        Assert.False(remaining.IsAutoNumbered);

        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(mixed.TaskId, mixed.ConfirmationToken);
        await service.StartAsync(CancellationToken.None);
        string? status = null;
        for (int i = 0; i < 60 && status is null or "Pending" or "Preparing" or "Running"; i++) {
            await Task.Delay(50);
            await using SqliteConnection check = await Open();
            status = await Text(check, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}");
        }
        await service.StopAsync(CancellationToken.None);

        Assert.Equal("Completed", status);
        Assert.True(File.Exists(alreadyRenamedPath));
        Assert.True(File.Exists(Path.Combine(Path.GetDirectoryName(Source)!, "ORG-002.mp4")));
        Assert.False(File.Exists(secondSource));
    }

    public Task DisposeAsync(){try{Directory.Delete(root,true);}catch{}return Task.CompletedTask;}
    private async Task<SqliteConnection> Open(){var c=new SqliteConnection($"Data Source={Database}");await c.OpenAsync();return c;}
    private static async Task Execute(SqliteConnection c,string sql,params(string,object?)[] p){await using var x=c.CreateCommand();x.CommandText=sql;foreach(var(n,v)in p)x.Parameters.AddWithValue(n,v??DBNull.Value);await x.ExecuteNonQueryAsync();}
    private static async Task<long> Scalar(SqliteConnection c,string sql){await using var x=c.CreateCommand();x.CommandText=sql;return Convert.ToInt64(await x.ExecuteScalarAsync()??0L);}
    private static async Task<string?> Text(SqliteConnection c,string sql){await using var x=c.CreateCommand();x.CommandText=sql;return(await x.ExecuteScalarAsync())?.ToString();}
    private static string Normalize(string path)=>Path.GetFullPath(path).Replace(Path.AltDirectorySeparatorChar,Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
}

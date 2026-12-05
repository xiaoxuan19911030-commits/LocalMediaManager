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

    [Fact]
    public async Task DryRunPreservesExistingPartNumbersAcrossMultiFileMovie()
    {
        string dirA = Path.Combine(root, "parts-a");
        string dirB = Path.Combine(root, "parts-b");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        string p2 = Path.Combine(dirA, "IPX-811+五星-part2.mp4");
        string p3 = Path.Combine(dirA, "IPX-811+五星-part3.mp4");
        string p1Swapped = Path.Combine(dirB, "START-082-raw-part1.mp4");
        string p2Swapped = Path.Combine(dirB, "START-082-raw-part2.mp4");
        await File.WriteAllBytesAsync(p2, [2, 2]);
        await File.WriteAllBytesAsync(p3, [3, 3]);
        await File.WriteAllBytesAsync(p1Swapped, [4, 4]);
        await File.WriteAllBytesAsync(p2Swapped, [5, 5]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                UPDATE Movies SET Code='IPX-811', Title='Movie 1' WHERE Id=1;
                UPDATE MediaFiles SET FilePath=$p2, NormalizedPath=$n2, FileName='IPX-811+五星-part2.mp4', IsPrimary=1 WHERE Id=1;
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,1,$p3,$n3,'IPX-811+五星-part3.mp4','.mp4',2,'Video','Local',0,'Present',0,$at,$at);

                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(2,'START-082','Swapped Primary',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(3,2,$s2,$ns2,'START-082-raw-part2.mp4','.mp4',2,'Video','Local',1,'Present',0,$at,$at),
                      (4,2,$s1,$ns1,'START-082-raw-part1.mp4','.mp4',2,'Video','Local',0,'Present',0,$at,$at);
                """,
                ("$p2", p2), ("$n2", Normalize(p2)),
                ("$p3", p3), ("$n3", Normalize(p3)),
                ("$s2", p2Swapped), ("$ns2", Normalize(p2Swapped)),
                ("$s1", p1Swapped), ("$ns1", Normalize(p1Swapped)),
                ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1, 2], "{Code}", null));

        Assert.Equal(0, preview.ConflictItems);
        OrganizerItem ipx2 = Assert.Single(preview.Items, i => i.MediaFileId == 1);
        OrganizerItem ipx3 = Assert.Single(preview.Items, i => i.MediaFileId == 2);
        OrganizerItem st1 = Assert.Single(preview.Items, i => i.MediaFileId == 4);
        OrganizerItem st2 = Assert.Single(preview.Items, i => i.MediaFileId == 3);

        Assert.EndsWith("IPX-811-part2.mp4", ipx2.DestinationPath);
        Assert.EndsWith("IPX-811-part3.mp4", ipx3.DestinationPath);
        Assert.EndsWith("START-082-part1.mp4", st1.DestinationPath);
        Assert.EndsWith("START-082-part2.mp4", st2.DestinationPath);
    }

    [Fact]
    public async Task ChainRenameShiftRecognizesBatchVacatedTargetAndExecutesInSafeOrder()
    {
        string dir = Path.GetDirectoryName(Source)!;
        string p2 = Path.Combine(dir, "ORG-001-part2.mp4");
        string p3 = Path.Combine(dir, "ORG-001-part3.mp4");
        await File.WriteAllBytesAsync(p2, [20, 21, 22]);
        await File.WriteAllBytesAsync(p3, [30, 31, 32]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                UPDATE MediaFiles SET FilePath=$p2, NormalizedPath=$n2, FileName='ORG-001-part2.mp4', IsPrimary=1 WHERE Id=1;
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,1,$p3,$n3,'ORG-001-part3.mp4','.mp4',3,'Video','Local',0,'Present',0,$at,$at);
                """,
                ("$p2", p2), ("$n2", Normalize(p2)),
                ("$p3", p3), ("$n3", Normalize(p3)),
                ("$at", at));
        }

        var custom = new Dictionary<long, string> {
            [1] = "ORG-001-part1.mp4",
            [2] = "ORG-001-part2.mp4",
        };
        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1], "{Code}", null, CustomFileNames: custom));

        Assert.Equal("PreviewReady", preview.Status);
        Assert.Equal(2, preview.ValidItems);
        Assert.Equal(0, preview.ConflictItems);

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
        string p1 = Path.Combine(dir, "ORG-001-part1.mp4");
        Assert.True(File.Exists(p1));
        Assert.True(File.Exists(p2));
        Assert.False(File.Exists(p3));
        Assert.Equal(new byte[] { 20, 21, 22 }, await File.ReadAllBytesAsync(p1));
        Assert.Equal(new byte[] { 30, 31, 32 }, await File.ReadAllBytesAsync(p2));
    }

    [Fact]
    public async Task ExecuteConfirmedSkipsExcludedMediaFileIdsAndBlocksBrokenDependency()
    {
        string dir = Path.GetDirectoryName(Source)!;
        string second = Path.Combine(dir, "second-movie.mp4");
        await File.WriteAllBytesAsync(second, [7, 8, 9]);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(2,'ORG-002','Second',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(2,2,$p,$n,'second-movie.mp4','.mp4',3,'Video','Local',1,'Present',0,$at,$at);
                """, ("$p", second), ("$n", Normalize(second)), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([1, 2], "{Code}", Destination));
        Assert.Equal(2, preview.ValidItems);

        // Unchecking all valid items must fail cleanly.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteConfirmedAsync(preview.TaskId, new OrganizerExecuteCommand(
                preview.ConfirmationToken, ExcludedMediaFileIds: [1, 2])));

        // Unchecking item #2 runs only item #1 and marks #2 as Skipped.
        OrganizerLaunchResult launch = await service.ExecuteConfirmedAsync(preview.TaskId, new OrganizerExecuteCommand(
            preview.ConfirmationToken, ExcludedMediaFileIds: [2]));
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
        Assert.False(File.Exists(Path.Combine(Destination, "ORG-002.mp4")));
        Assert.True(File.Exists(second));
        await using SqliteConnection verify = await Open();
        Assert.Equal("DbUpdated", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND MediaFileId=1"));
        Assert.Equal("Skipped", await Text(verify, $"SELECT Status FROM FileOperationJournal WHERE TaskId={preview.TaskId} AND MediaFileId=2"));

        // Chain dependency safety: if item #2 targets #3's source path while #3 is unchecked, reject cleanly.
        string chainA = Path.Combine(dir, "chain-a.mp4");
        string chainB = Path.Combine(dir, "chain-b.mp4");
        await File.WriteAllBytesAsync(chainA, [1]);
        await File.WriteAllBytesAsync(chainB, [2]);
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(3,'ORG-003','Chain3',0,0,'pending','Test',$at,$at),
                      (4,'ORG-004','Chain4',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(3,3,$pa,$na,'chain-a.mp4','.mp4',1,'Video','Local',1,'Present',0,$at,$at),
                      (4,4,$pb,$nb,'chain-b.mp4','.mp4',1,'Video','Local',1,'Present',0,$at,$at);
                """, ("$pa", chainA), ("$na", Normalize(chainA)), ("$pb", chainB), ("$nb", Normalize(chainB)), ("$at", at));
        }
        OrganizerPreview chainPreview = await service.DryRunAsync(new([3, 4], "{Code}", null,
            CustomFileNames: new Dictionary<long, string> { [3] = "chain-b.mp4", [4] = "chain-c.mp4" }));
        Assert.Equal(2, chainPreview.ValidItems);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ExecuteConfirmedAsync(chainPreview.TaskId, new OrganizerExecuteCommand(
                chainPreview.ConfirmationToken, ExcludedMediaFileIds: [4])));
    }

    [Fact]
    public async Task MixedEditionMovieOmitsPartSuffixesStripsLegacyPartsAndUsesPerFileLabels()
    {
        string dir = Path.Combine(root, "mixed-editions");
        Directory.CreateDirectory(dir);
        string ucPath = Path.Combine(dir, "ABP-555-UC-part1.mp4");
        string cPath = Path.Combine(dir, "ABP-555-part2.mp4");
        await File.WriteAllBytesAsync(ucPath, [1, 2]);
        await File.WriteAllBytesAsync(cPath, [3, 4]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(50,'ABP-555','Mixed Edition Movie',0,1,'complete','Test',$at,$at);
                INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt)
                VALUES(101,'无码','无码','User',$at,$at),(102,'有码','有码','User',$at,$at),(103,'中文字幕','中文字幕','User',$at,$at);
                INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(50,101,$at),(50,102,$at),(50,103,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(501,50,$uc,$nuc,'ABP-555-UC-part1.mp4','.mp4',2,'Video','Local',1,'Present',0,$at,$at),
                      (502,50,$c,$nc,'ABP-555-part2.mp4','.mp4',2,'Video','Local',0,'Present',0,$at,$at);
                """, ("$uc", ucPath), ("$nuc", Normalize(ucPath)), ("$c", cPath), ("$nc", Normalize(cPath)), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview withLabel = await service.DryRunAsync(new([50], "{Code}+{Label}", null, "+", "+"));
        Assert.Equal(0, withLabel.ConflictItems);
        OrganizerItem ucItem = Assert.Single(withLabel.Items, i => i.MediaFileId == 501);
        OrganizerItem cItem = Assert.Single(withLabel.Items, i => i.MediaFileId == 502);
        Assert.DoesNotContain("-part", ucItem.DestinationPath, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("-part", cItem.DestinationPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("ABP-555+无码+中文字幕.mp4", ucItem.DestinationPath);
        Assert.EndsWith("ABP-555+有码.mp4", cItem.DestinationPath);

        OrganizerPreview codeOnly = await service.DryRunAsync(new([50], "{Code}", null));
        Assert.Equal(0, codeOnly.ConflictItems);
        Assert.EndsWith("ABP-555-无码.mp4", Assert.Single(codeOnly.Items, i => i.MediaFileId == 501).DestinationPath);
        Assert.EndsWith("ABP-555-有码.mp4", Assert.Single(codeOnly.Items, i => i.MediaFileId == 502).DestinationPath);
    }

    [Fact]
    public async Task SameEditionNonPartDuplicatesFlagOptionAConflictInsteadOfAddingPartSuffixes()
    {
        string dir = Path.Combine(root, "same-edition-dup");
        Directory.CreateDirectory(dir);
        string p1 = Path.Combine(dir, "SSIS-101.mp4");
        string p2 = Path.Combine(dir, "SSIS-101-copy.mp4");
        await File.WriteAllBytesAsync(p1, [1]);
        await File.WriteAllBytesAsync(p2, [2]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(60,'SSIS-101','Duplicate Censored',0,1,'complete','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES(601,60,$p1,$n1,'SSIS-101.mp4','.mp4',1,'Video','Local',1,'Present',0,$at,$at),
                      (602,60,$p2,$n2,'SSIS-101-copy.mp4','.mp4',1,'Video','Local',0,'Present',0,$at,$at);
                """, ("$p1", p1), ("$n1", Normalize(p1)), ("$p2", p2), ("$n2", Normalize(p2)), ("$at", at));
        }

        var service = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview preview = await service.DryRunAsync(new([60], "{Code}", null));

        Assert.Equal(0, preview.ValidItems);
        Assert.Equal(2, preview.ConflictItems);
        Assert.All(preview.Items, item => {
            Assert.False(item.Valid);
            Assert.DoesNotContain("-part", item.DestinationPath, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("同版本目标文件名冲突", item.Conflict ?? string.Empty);
        });
    }

    public Task DisposeAsync(){try{Directory.Delete(root,true);}catch{}return Task.CompletedTask;}
    private async Task<SqliteConnection> Open(){var c=new SqliteConnection($"Data Source={Database}");await c.OpenAsync();return c;}
    private static async Task Execute(SqliteConnection c,string sql,params(string,object?)[] p){await using var x=c.CreateCommand();x.CommandText=sql;foreach(var(n,v)in p)x.Parameters.AddWithValue(n,v??DBNull.Value);await x.ExecuteNonQueryAsync();}
    private static async Task<long> Scalar(SqliteConnection c,string sql){await using var x=c.CreateCommand();x.CommandText=sql;return Convert.ToInt64(await x.ExecuteScalarAsync()??0L);}
    private static async Task<string?> Text(SqliteConnection c,string sql){await using var x=c.CreateCommand();x.CommandText=sql;return(await x.ExecuteScalarAsync())?.ToString();}
    private static string Normalize(string path)=>Path.GetFullPath(path).Replace(Path.AltDirectorySeparatorChar,Path.DirectorySeparatorChar).TrimEnd(Path.DirectorySeparatorChar).ToUpperInvariant();
}

using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    private async Task<string> AddDuplicateKeeperAsync()
    {
        string keeperFile = Path.Combine(root, "SONE-104-KEEP.mp4");
        await File.WriteAllBytesAsync(keeperFile, [5, 6, 7, 8]);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using var db = await Open();
        await Execute(db, """
            INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
            VALUES(2,'SONE-104','Keep',0,0,'pending','Test',$at,$at)
            """, ("$at", at));
        await Execute(db, """
            INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
            VALUES(2,2,$path,$path,'SONE-104-KEEP.mp4','.mp4',4,'Video','Test',1,'Present',$at,$at)
            """, ("$path", keeperFile), ("$at", at));
        return keeperFile;
    }

    private async Task<string> AddDuplicateSourceAsync()
    {
        string sourceFile = Path.Combine(root, "SONE-104-THIRD.mp4");
        await File.WriteAllBytesAsync(sourceFile, [9, 10, 11]);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using var db = await Open();
        await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'SONE-104','Third',0,0,'pending','Test',$at,$at)", ("$at", at));
        await Execute(db, "INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(3,3,$path,$path,'SONE-104-THIRD.mp4','.mp4',3,'Video','Test',1,'Present',$at,$at)", ("$path", sourceFile), ("$at", at));
        return sourceFile;
    }

    [Fact]
    public async Task DuplicatePermanentDeleteProtectsKeeperAndMergesOnlyWithCommittedSourceDeletion()
    {
        string keeperFile = await AddDuplicateKeeperAsync();
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, "UPDATE UserMovieState SET Notes='manual note',PlayCount=3,LastPlayedAt='2026-10-20T00:00:00Z' WHERE MovieId=1");
            await Execute(db, "INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(100,'Personal','personal',$at,$at)", ("$at", at));
            await Execute(db, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,100,$at)", ("$at", at));
            await Execute(db, "INSERT INTO PlayHistory(MovieId,MediaFileId,StartedAt,PositionSeconds,DurationSeconds) VALUES(1,1,$at,5,10)", ("$at", at));
            await Execute(db, "INSERT INTO PlayHistory(MovieId,MediaFileId,StartedAt,PositionSeconds,DurationSeconds) VALUES(2,2,$at,6,11)", ("$at", at));
        }
        using var service = PermanentService(new TestPermanentFiles());
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        Assert.True(preview.CanExecute);
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        await using (var pending = await Open()) {
            Assert.Equal(1, await Scalar(pending, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
            Assert.Equal(1, await Scalar(pending, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.Equal(0, await Scalar(pending, "SELECT COUNT(*) FROM UserMovieState WHERE MovieId=2"));
        }
        await service.StartAsync(default);
        try { Assert.Equal("Completed", await AwaitDelete(launch.TaskId)); }
        finally { await service.StopAsync(default); }
        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=2"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$task", ("$task", launch.TaskId)));
        Assert.Equal(1, await Scalar(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal(4, await Scalar(verify, "SELECT UserRating FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal(3, await Scalar(verify, "SELECT PlayCount FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal("manual note", await Text(verify, "SELECT Notes FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=100"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM PlayHistory WHERE MovieId=2 AND MediaFileId IS NULL"));
        Assert.Equal(2, await Scalar(verify, "SELECT COUNT(*) FROM PlayHistory WHERE MovieId=2"));
        Assert.Equal(2, await Scalar(verify, "SELECT COUNT(*) FROM PlayHistory"));
        Assert.Equal("2026-10-20T00:00:00Z", await Text(verify, "SELECT LastPlayedAt FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
        Assert.False(File.Exists(media));
        Assert.True(File.Exists(keeperFile));
    }

    [Fact]
    public async Task LateRatingConflictKeepsMovieAndReceiptThenRetryMergesOnce()
    {
        await AddDuplicateKeeperAsync();
        var files = new TestPermanentFiles { Entered = new(), Release = new() };
        using var service = PermanentService(files);
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        await service.StartAsync(default);
        try {
            await files.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using (var change = await Open()) {
                string at = DateTimeOffset.UtcNow.ToString("O");
                await Execute(change, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPositionSeconds,UpdatedAt) VALUES(2,1,5,1,7,0,$at)", ("$at", at));
                await Execute(change, "INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(101,'Added while deleting','added while deleting',$at,$at)", ("$at", at));
                await Execute(change, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(2,101,$at)", ("$at", at));
            }
            files.Release.TrySetResult();
            Assert.NotEqual("Completed", await AwaitDelete(launch.TaskId));
            await using (var failed = await Open()) {
                Assert.Equal(1, await Scalar(failed, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Equal(1, await Scalar(failed, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=1 AND TaskId=$task", ("$task", launch.TaskId)));
                Assert.Equal(1, await Scalar(failed, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
                Assert.Equal(0, await Scalar(failed, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
                Assert.Equal(7, await Scalar(failed, "SELECT PlayCount FROM UserMovieState WHERE MovieId=2"));
                using var result = System.Text.Json.JsonDocument.Parse((await Text(failed, "SELECT ResultJson FROM Tasks WHERE Id=$task", ("$task", launch.TaskId)))!);
                Assert.Contains("评分冲突", result.RootElement.GetProperty("Items")[0].GetProperty("Message").GetString());
            }
            Assert.False(File.Exists(media));
            await using (var resolve = await Open())
                await Execute(resolve, "UPDATE UserMovieState SET UserRating=4 WHERE MovieId=2");
            await service.RetryAsync(launch.TaskId);
            Assert.Equal("Completed", await AwaitDelete(launch.TaskId));
            await using var verify = await Open();
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.Equal(9, await Scalar(verify, "SELECT PlayCount FROM UserMovieState WHERE MovieId=2"));
            Assert.Equal(1, await Scalar(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=2"));
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=101"));
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$task", ("$task", launch.TaskId)));
        } finally { files.Release.TrySetResult(); await service.StopAsync(default); }
    }

    [Fact]
    public async Task PartialFailureRetainsKeeperFenceAndRetryMergesRemainingSourceOnce()
    {
        await AddDuplicateKeeperAsync();
        string thirdFile = await AddDuplicateSourceAsync();
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, "UPDATE UserMovieState SET PlayCount=2 WHERE MovieId=1");
            await Execute(db, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPositionSeconds,UpdatedAt) VALUES(3,0,4,1,3,0,$at)", ("$at", at));
        }
        var files = new TestPermanentFiles { FailPath = thirdFile };
        using var service = PermanentService(files);
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2, 3]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 2));
        await service.StartAsync(default);
        try {
            Assert.Equal("CompletedWithErrors", await AwaitDelete(launch.TaskId));
            await using (var partial = await Open()) {
                Assert.Equal(0, await Scalar(partial, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Equal(1, await Scalar(partial, "SELECT COUNT(*) FROM Movies WHERE Id=3"));
                Assert.Equal(2, await Scalar(partial, "SELECT PlayCount FROM UserMovieState WHERE MovieId=2"));
                Assert.Equal(1, await Scalar(partial, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
                Assert.Equal(1, await Scalar(partial, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
            }
            files.FailPath = null;
            await service.RetryAsync(launch.TaskId);
            Assert.Equal("Completed", await AwaitDelete(launch.TaskId));
            await using var done = await Open();
            Assert.Equal(0, await Scalar(done, "SELECT COUNT(*) FROM Movies WHERE Id IN (1,3)"));
            Assert.Equal(5, await Scalar(done, "SELECT PlayCount FROM UserMovieState WHERE MovieId=2"));
            Assert.Equal(2, await Scalar(done, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='DuplicateMerge'"));
            Assert.Equal(0, await Scalar(done, "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$task", ("$task", launch.TaskId)));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task CancelledDuplicateKeepsRecoveryInstructionsAndCanRetry()
    {
        await AddDuplicateKeeperAsync();
        var files = new TestPermanentFiles { Entered = new(), Release = new() };
        using var service = PermanentService(files);
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        await service.StartAsync(default);
        try {
            await files.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var cancelled = await service.CancelAsync(launch.TaskId);
            Assert.Contains("重试原任务", cancelled.Message);
            files.Release.TrySetResult();
            Assert.Equal("Cancelled", await AwaitDelete(launch.TaskId));
            await using (var inspect = await Open()) {
                Assert.Equal(1, await Scalar(inspect, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Equal(1, await Scalar(inspect, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
                Assert.Contains("重试原任务", (await Text(inspect, "SELECT ResultSummary FROM Tasks WHERE Id=$task", ("$task", launch.TaskId)))!);
            }
            await service.RetryAsync(launch.TaskId);
            Assert.Equal("Completed", await AwaitDelete(launch.TaskId));
        } finally { files.Release.TrySetResult(); await service.StopAsync(default); }
    }

    [Fact]
    public async Task DuplicateConfirmationRejectsWrongCountAndKeeperCannotBeDeletedWhilePending()
    {
        await AddDuplicateKeeperAsync();
        using var service = PermanentService(new TestPermanentFiles());
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => organizer.ExecuteAsync(
            new(groups, "permanent", true, preview.ConfirmationToken, true, 2)));
        await using (var db = await Open())
            Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => organizer.ExecuteAsync(
            new(groups, "permanent", true, preview.ConfirmationToken, true, 1)));
        var keeperPreview = await writer.PreviewDeleteMovieAsync(2);
        await Assert.ThrowsAsync<SqliteException>(() => writer.DeleteMovieAsync(2, new(keeperPreview.ConfirmationToken)));
        await using (var verify = await Open()) {
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=2"));
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
        }
        await Assert.ThrowsAsync<ArgumentException>(() => organizer.PreviewAsync(new([
            new DuplicateDeleteGroupCommand("first", 2, [1, 2]),
            new DuplicateDeleteGroupCommand("second", 1, [1, 2])
        ], "permanent")));
    }

    [Fact]
    public async Task DuplicatePermanentPreviewBlocksManualConflictsAndSharedVideo()
    {
        await AddDuplicateKeeperAsync();
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, "UPDATE UserMovieState SET Notes='source note' WHERE MovieId=1");
            await Execute(db, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPositionSeconds,Notes,UpdatedAt) VALUES(2,0,5,1,0,0,'keeper note',$at)", ("$at", at));
        }
        using var service = PermanentService(new TestPermanentFiles());
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var conflict = await organizer.PreviewAsync(new(groups, "permanent"));
        Assert.False(conflict.CanExecute);
        Assert.Contains(conflict.Blockers, item => item.Contains("评分冲突"));
        Assert.Contains(conflict.Blockers, item => item.Contains("用户备注冲突"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => organizer.ExecuteAsync(
            new(groups, "permanent", true, conflict.ConfirmationToken, true, 1)));
        await using (var db = await Open()) {
            Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
            await Execute(db, "UPDATE UserMovieState SET Notes=NULL,UserRating=4 WHERE MovieId=2");
            await Execute(db, "INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(4,2,$path,$path,'shared.mp4','.mp4',4,'Video','Test',0,'Present',$at,$at)", ("$path", media), ("$at", at));
        }
        // Non-duplicate permanent delete still strictly rejects shared video paths.
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewAsync(new([1], "permanent")));
        // Duplicate organizer retains the shared disk file instead of blocking, setting WillDelete=false and Status='Shared'.
        DuplicateDeletePreview sharedPreview = await organizer.PreviewAsync(new(groups, "permanent"));
        Assert.True(sharedPreview.CanExecute);
        Assert.Equal(0, sharedPreview.SafeDelete.EstimatedBytes);
        SafeDeletePathPreview sharedVideo = Assert.Single(Assert.Single(sharedPreview.SafeDelete.Items).Files, f => f.Kind == "Video");
        Assert.False(sharedVideo.WillDelete);
        Assert.Equal("Shared", sharedVideo.Status);
        await using (var verify = await Open()) {
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia'"));
            Assert.True(File.Exists(media));
        }
    }

    [Fact]
    public async Task KeeperFenceFailureRollsBackQueueAndLeavesUserStateUnmerged()
    {
        await AddDuplicateKeeperAsync();
        using var service = PermanentService(new TestPermanentFiles());
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        await using (var db = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(db, "INSERT INTO Tasks(Id,TaskType,Status,Stage,CreatedAt,UpdatedAt) VALUES(999,'DeleteMedia','Failed','Failed',$at,$at)", ("$at", at));
            await Execute(db, "INSERT INTO DeleteProtections(ProtectionKey,MovieId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('other:2',2,999,'{}','',$at)", ("$at", at));
        }
        await Assert.ThrowsAsync<SqliteException>(() => organizer.ExecuteAsync(
            new(groups, "permanent", true, preview.ConfirmationToken, true, 1)));
        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='DeleteMedia' AND Id<>999"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM UserMovieState WHERE MovieId=2"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.True(File.Exists(media));
    }

    [Fact]
    public async Task AcceptanceLogFailureStillReturnsCommittedTaskAndKeeperFence()
    {
        await AddDuplicateKeeperAsync();
        await using var logs = TaskLogService.CreateForHarness(Database, new RejectingTaskLogSink());
        using var service = new SafeDeleteWorkflowService(Database, writer, logs,
            permanentFiles: new TestPermanentFiles(), orphanImageRoot: root);
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        Assert.True(launch.TaskId > 0);
        Assert.Equal("Pending", launch.Status);
        await using var verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE Id=$task AND Status='Pending'", ("$task", launch.TaskId)));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections WHERE MovieId=2 AND TaskId=$task", ("$task", launch.TaskId)));
        Assert.True(File.Exists(media));
    }

    [Fact]
    public async Task DuplicateMergeRespectsMovieTagExclusions()
    {
        await AddDuplicateKeeperAsync();
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, "UPDATE UserMovieState SET UserRating=0, HasUserRating=0, Notes=NULL WHERE MovieId=1");
            await Execute(db, """
                CREATE TABLE IF NOT EXISTS MovieTagExclusions(MovieId INTEGER NOT NULL, TagId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, TagId));
                INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(201,'ExcludedForKeeper','excludedforkeeper',$at,$at),(202,'AllowedTag','allowedtag',$at,$at);
                INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,201,$at),(1,202,$at);
                INSERT INTO MovieTagExclusions(MovieId,TagId,CreatedAt) VALUES(2,201,$at);
                """, ("$at", at));
        }

        using var service = PermanentService(new TestPermanentFiles());
        var organizer = new DuplicateOrganizerWorkflowService(Database, service);
        var groups = new[] { new DuplicateDeleteGroupCommand("code:SONE-104", 2, [1, 2]) };
        var preview = await organizer.PreviewAsync(new(groups, "permanent"));
        var launch = await organizer.ExecuteAsync(new(groups, "permanent", true, preview.ConfirmationToken, true, 1));
        await service.StartAsync(default);
        try { Assert.Equal("Completed", await AwaitDelete(launch.TaskId)); }
        finally { await service.StopAsync(default); }

        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=201"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=202"));
    }

    private sealed class RejectingTaskLogSink : ITaskLogSink
    {
        public Task WriteAsync(TaskLogEntry entry, CancellationToken token) => throw new IOException("isolated log sink failure");
    }
}

using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    [Fact]
    public async Task ThousandsOfTerminalTasksCleanWhileSnapshotRecoveryAndActiveWorkRemain()
    {
        await using var db = await Open();
        await Execute(db, """
            INSERT INTO Tasks(Id,TaskType,Status,TotalItems,CompletedItems,CreatedAt,UpdatedAt)
            VALUES(1,'OrphanResourceScan','Completed',0,0,'at','at'),(2,'DeleteResources','Failed',1,0,'at','at'),
                  (3,'Sync','Running',1,0,'at','at'),(4,'Sync','Pending',1,0,'at','at'),(5,'Sync','Paused',1,0,'at','at');
            UPDATE OrphanResourceScan SET CompletedTaskId=1,LastTaskId=1 WHERE Id=1;
            INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,PathKey,UpdatedAt) VALUES(1,999,'Metadata','fixture','at');
            INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('resource:1',1,2,'{}','fixture','at');
            WITH RECURSIVE n(x) AS (VALUES(10) UNION ALL SELECT x+1 FROM n WHERE x<3009)
            INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,UpdatedAt)
            SELECT x,'GeneratedCover',CASE x%7 WHEN 0 THEN 'Completed' WHEN 1 THEN 'Failed' WHEN 2 THEN 'Cancelled'
            WHEN 3 THEN 'CompletedWithErrors' WHEN 4 THEN 'CompletedWithWarnings' WHEN 5 THEN 'NoResult' ELSE 'Blocked' END,'at','at' FROM n;
            INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt) SELECT Id,'Info','fixture','at' FROM Tasks;
            """);
        var service = new TaskCommandService(Database, null!, null!, null!, null!, null!, null!, null!);
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var results = await Task.WhenAll(service.CleanupAsync("terminal"), service.CleanupAsync("terminal"));
        Assert.Equal(3000, results.Sum(r => r.Count));
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(10), timer.Elapsed.ToString());
        Assert.Equal(5, await Scalar(db, "SELECT COUNT(*) FROM Tasks"));
        Assert.Equal(5, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs"));
        Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM Movies"));
        Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM UserMovieState WHERE IsFavorite=1 AND UserRating=4"));
        TaskCleanupResult hidden = await service.DeleteAsync(2);
        Assert.Equal(1, hidden.Count);
        Assert.Equal(4, (await ProductReader.ReadTasksPageAsync(Database, 50, 0)).Total);
        Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=2"));
        Assert.Equal(5, await Scalar(db, "SELECT COUNT(*) FROM TaskLogs"));
        TaskCleanupResult hiddenSnapshot = await service.DeleteAsync(1);
        Assert.Equal(1, hiddenSnapshot.Count);
        Assert.Equal(3, (await ProductReader.ReadTasksPageAsync(Database, 50, 0)).Total);
        Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM OrphanResourceScan WHERE CompletedTaskId=1"));
        Assert.Equal(2, await Scalar(db, "SELECT COUNT(*) FROM Tasks WHERE Id IN (1,2)"));
        Assert.Equal(0, (await service.CleanupAsync("terminal")).Count);
        Assert.Equal(5, await Scalar(db, "SELECT COUNT(*) FROM Tasks"));
        Assert.True(File.Exists(media)); Assert.True(File.Exists(nfo));
    }

    [Fact]
    public async Task CleanupHonorsAttentionAndTypeFilters()
    {
        await using var db = await Open();
        await Execute(db,"""
            INSERT INTO Tasks(TaskType,Status,CreatedAt,UpdatedAt) VALUES
            ('Sync','Failed','at','at'),('Sync','Completed','at','at'),('GeneratedCover','NoResult','at','at'),
            ('Sync','NoResult','at','at'),('Sync','Blocked','at','at');
            """);
        var service = new TaskCommandService(Database, null!, null!, null!, null!, null!, null!, null!);
        Assert.Equal(3, (await service.CleanupAsync("attention", "Sync")).Count);
        Assert.Equal(2, await Scalar(db,"SELECT COUNT(*) FROM Tasks"));
    }

    [Fact]
    public async Task BatchCancelAccepts98TasksWithoutWaitingAndIsIdempotent()
    {
        await using var db = await Open();
        await Execute(db,"""
            WITH RECURSIVE n(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM n WHERE x<98)
            INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,UpdatedAt) SELECT x,'Sync',CASE x%3 WHEN 0 THEN 'Running' WHEN 1 THEN 'Pending' ELSE 'Paused' END,'at','at' FROM n;
            INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,UpdatedAt) VALUES(99,'Sync','Completed','at','at');
            """);
        var service = new TaskCommandService(Database, null!, null!, null!, null!, null!, null!, null!);
        var ids = Enumerable.Range(1,99).Select(i=>(long)i).ToArray();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        Assert.Equal(98, (await service.CancelBatchAsync(ids)).Count);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(2), timer.Elapsed.ToString());
        Assert.Equal(0, (await service.CancelBatchAsync(ids)).Count);
        Assert.Equal(98, await Scalar(db,"SELECT COUNT(*) FROM Tasks WHERE Status='Cancelled' AND CancellationRequested=1"));
        Assert.Equal(1, await Scalar(db,"SELECT COUNT(*) FROM Tasks WHERE Status='Completed'"));
        Assert.Equal(98, await Scalar(db,"SELECT COUNT(*) FROM TaskLogs"));
    }
}

using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    [Fact]
    public async Task AllMatchingPreviewSelectsBeyondPageAndExplicitLimitButHonorsExclusions()
    {
        const int count = 501;
        const string metadata = "{\"source\":\"isolated-test\"}";
        string ticket = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(metadata)));
        await using (var db = await Open()) {
            await using SqliteTransaction tx = (SqliteTransaction)await db.BeginTransactionAsync();
            await Execute(db, tx, "UPDATE OrphanResourceScan SET Status='Completed',CompletedTaskId=9000,CompletedAt='at',Confirmed=$count WHERE Id=1", ("$count", count));
            for (int id = 1000; id < 1000 + count; id++) {
                await Execute(db, tx, "INSERT INTO RetainedResources(Id,Kind,PathKey,MetadataJson,Classification,UpdatedAt) VALUES($id,'Metadata',$key,$metadata,'Confirmed','at')", ("$id", id), ("$key", "bulk-" + id), ("$metadata", metadata));
                await Execute(db, tx, "INSERT INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES(9000,$id,'Confirmed','test',1,$ticket)", ("$id", id), ("$ticket", ticket));
            }
            await Execute(db, tx, "INSERT INTO RetainedResources(Id,Kind,PathKey,MetadataJson,Classification,UpdatedAt) VALUES(1600,'Metadata','bulk-possible',$metadata,'Possible','at')", ("$metadata", metadata));
            await Execute(db, tx, "INSERT INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES(9000,1600,'Possible','test',1,$ticket)", ("$ticket", ticket));
            await tx.CommitAsync();
        }
        using var service = PermanentService(new TestPermanentFiles());
        var firstPage = await service.OrphanPageAsync(null, "Confirmed", 200, 0);
        Assert.Equal(count, firstPage.Total);
        Assert.Equal(200, firstPage.Items.Count);
        await Assert.ThrowsAsync<ArgumentException>(() => service.PreviewOrphanCleanAsync(new(Enumerable.Range(1000, count).Select(id => (long)id).ToArray())));

        var all = await service.PreviewOrphanCleanAsync(new([], AllMatching: true, Kind: "Metadata"));
        Assert.Equal(count, all.Items.Count);
        Assert.Contains(all.Items, item => item.Id == 1500);
        Assert.DoesNotContain(all.Items, item => item.Id == 1600);

        var excluded = await service.PreviewOrphanCleanAsync(new([], AllMatching: true, Kind: "Metadata", ExcludedIds: [1500]));
        Assert.Equal(count - 1, excluded.Items.Count);
        Assert.DoesNotContain(excluded.Items, item => item.Id == 1500);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedFileIdentityReleasesOnlyWhenNoRecoveryFileIsStaged(bool hasStagedFile)
    {
        string path=Path.Combine(root,"stale-plan.jpg");
        await File.WriteAllTextAsync(path,"original");
        await using(var db=await Open()) await Execute(db,"INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES(77,999,'Poster',$path,$key,'at')",("$path",path),("$key",Path.GetFullPath(path)));
        var files=new ContentIdentityFiles { HasStagedFile=hasStagedFile };
        using var scanner=PermanentService(files);
        await scanner.StartAsync(default);
        try { var scan=await scanner.StartOrphanScanAsync(); Assert.Equal("Completed",await AwaitDelete(scan.TaskId)); }
        finally { await scanner.StopAsync(default); }

        var page=await scanner.OrphanPageAsync(null,"Confirmed",100,0);
        var preview=await scanner.PreviewOrphanCleanAsync(new([77]));
        var submitted=await scanner.ExecuteOrphanCleanAsync(new(preview.ConfirmationToken,preview.Items.Count));
        await File.WriteAllTextAsync(path,"replacement from another owner");

        using var resumed=PermanentService(files);
        await resumed.StartAsync(default);
        try {
            Assert.Equal("Failed",await AwaitDelete(submitted.TaskId));
            await using(var db=await Open()) {
                string logs=(await Text(db,"SELECT group_concat(Message,' | ') FROM TaskLogs WHERE TaskId=$id",("$id",submitted.TaskId)))!;
                if(hasStagedFile) {
                    Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections WHERE ResourceId=77"));
                    Assert.Equal("PendingScan",await Text(db,"SELECT Classification FROM RetainedResources WHERE Id=77"));
                    Assert.Contains("保护状态保留",logs);
                } else {
                    Assert.Equal(0,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections WHERE ResourceId=77"));
                    Assert.Equal("PendingScan",await Text(db,"SELECT Classification FROM RetainedResources WHERE Id=77"));
                    Assert.Contains("解除保护",logs);
                }
            }
            Assert.Equal("replacement from another owner",await File.ReadAllTextAsync(path));
            if(hasStagedFile) return;

            var fresh=await resumed.StartOrphanScanAsync();
            Assert.Equal("Completed",await AwaitDelete(fresh.TaskId));
            var refreshed=await resumed.PreviewOrphanCleanAsync(new([77]));
            Assert.NotEqual(page.Items.Single(i=>i.Id==77).IdentityTicket,refreshed.Items.Single().IdentityTicket);
            var retry=await resumed.ExecuteOrphanCleanAsync(new(refreshed.ConfirmationToken,refreshed.Items.Count));
            Assert.NotEqual(submitted.TaskId,retry.TaskId);
            Assert.Equal("Completed",await AwaitDelete(retry.TaskId));
            Assert.False(File.Exists(path));
            await using var verify=await Open();
            Assert.Equal(0,await Scalar(verify,"SELECT COUNT(*) FROM DeleteProtections WHERE ResourceId=77"));
            Assert.Equal("Deleted",await Text(verify,"SELECT Classification FROM RetainedResources WHERE Id=77"));
        } finally { await resumed.StopAsync(default); }
    }

    [Fact]
    public async Task FastDeleteRetainsAssetsAndSnapshotCleanupRevalidatesSharedReferences()
    {
        string poster=Path.Combine(root,"exclusive.jpg"), unknown=Path.Combine(root,"unknown.jpg");
        await File.WriteAllTextAsync(poster,"poster"); await File.WriteAllTextAsync(unknown,"unknown ownership");
        await using(var db=await Open()) await Execute(db,"INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(1,'Poster',$p,'at','at')",("$p",poster));
        using var service=PermanentService(new TestPermanentFiles());
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var deletion=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(deletion.TaskId));
            Assert.False(File.Exists(media)); Assert.True(File.Exists(nfo)); Assert.True(File.Exists(poster));
            Assert.Equal("Never",(await service.OrphanSummaryAsync()).Status);
            var scan=await service.StartOrphanScanAsync();
            Assert.Equal("Completed",await AwaitDelete(scan.TaskId));
            var summary=await service.OrphanSummaryAsync(); Assert.Equal(3,summary.Confirmed); Assert.False(summary.Stale);
            var candidates=await service.OrphanPageAsync(null,"Confirmed",100,0);
            Assert.Contains(candidates.Items,i=>i.Path==nfo); Assert.Contains(candidates.Items,i=>i.Path==poster);
            Assert.Contains((await service.OrphanPageAsync(null,"Possible",100,0)).Items,i=>i.Path==unknown);
            long unknownId=(await service.OrphanPageAsync(null,"Possible",100,0)).Items.Single(i=>i.Path==unknown).Id;
            await Assert.ThrowsAsync<InvalidOperationException>(()=>service.PreviewOrphanCleanAsync(new([unknownId])));
            var cleanupPreview=await service.PreviewOrphanCleanAsync(new(candidates.Items.Select(i=>i.Id).ToArray()));
            // A new valid reference after preview MUST prevent cleanup of that
            // file; other independent resources may complete safely.
            await using(var db=await Open()) {
                await Execute(db,"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'KEEP','Keep',0,0,'pending','Test','at','at')");
                await Execute(db,"INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt) VALUES(2,'Poster',$p,'at','at')",("$p",poster));
            }
            Assert.True((await service.OrphanSummaryAsync()).Stale);
            var cleanup=await service.ExecuteOrphanCleanAsync(new(cleanupPreview.ConfirmationToken,cleanupPreview.Items.Count));
            Assert.Equal("CompletedWithErrors",await AwaitDelete(cleanup.TaskId));
            Assert.True(File.Exists(poster)); Assert.True(File.Exists(unknown)); Assert.False(File.Exists(nfo));
            Assert.Equal(1,(await service.OrphanSummaryAsync()).Confirmed);
            await using(var db=await Open()) {
                Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Movies"));
                Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM Images WHERE MovieId=2"));
                Assert.Equal(0,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections"));
            }
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task ResourcePartialFailureKeepsFenceAndCanRetryOriginalTaskAfterRestart()
    {
        var files=new TestPermanentFiles();
        using var first=PermanentService(files);
        var preview=await first.PreviewAsync(new([1],"permanent"));
        var deletion=await first.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await first.StartAsync(default);
        long cleanupId;
        try {
            Assert.Equal("Completed",await AwaitDelete(deletion.TaskId));
            var scan=await first.StartOrphanScanAsync();Assert.Equal("Completed",await AwaitDelete(scan.TaskId));
            var candidates=await first.OrphanPageAsync(null,"Confirmed",100,0);
            var confirm=await first.PreviewOrphanCleanAsync(new(candidates.Items.Select(i=>i.Id).ToArray()));
            files.FailPath=nfo;
            var cleanup=await first.ExecuteOrphanCleanAsync(new(confirm.ConfirmationToken,confirm.Items.Count));cleanupId=cleanup.TaskId;
            Assert.Equal("CompletedWithErrors",await AwaitDelete(cleanupId)); Assert.True(File.Exists(nfo));
            await using var db=await Open();
            Assert.Equal(1,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$id",("$id",cleanupId)));
            await Assert.ThrowsAnyAsync<Exception>(()=>Execute(db,"DELETE FROM Tasks WHERE Id=$id",("$id",cleanupId)));
        } finally { await first.StopAsync(default); }
        using var resumed=PermanentService(new TestPermanentFiles());
        var remaining=await resumed.OrphanPageAsync(null,"Confirmed",200,0);
        var repeatedPreview=await resumed.PreviewOrphanCleanAsync(new(remaining.Items.Select(i=>i.Id).ToArray()));
        var reused=await resumed.ExecuteOrphanCleanAsync(new(repeatedPreview.ConfirmationToken,repeatedPreview.Items.Count));
        Assert.Equal(cleanupId,reused.TaskId);
        await resumed.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(cleanupId)); Assert.False(File.Exists(nfo));
            await using var db=await Open();Assert.Equal(0,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections"));
        } finally { await resumed.StopAsync(default); }
    }

    [Fact]
    public async Task DuplicateConfirmationsReuseQueuedTaskAndFreshPreviewUsesCurrentIdentity()
    {
        var files=new ContentIdentityFiles();
        using var service=new SafeDeleteWorkflowService(Database,writer,new TaskLogService(Database),permanentFiles:files,orphanImageRoot:root);
        var preview=await service.PreviewAsync(new([1],"permanent"));
        var deletion=await service.ExecuteAsync(new SafeDeletePreviewCommand([1],"permanent"),new(preview.ConfirmationToken,true,1,true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(deletion.TaskId));
            var scan=await service.StartOrphanScanAsync(); Assert.Equal("Completed",await AwaitDelete(scan.TaskId));
        } finally { await service.StopAsync(default); }
        // The confirmed resource still has the same path/ownership but the old
        // snapshot ticket no longer describes its content.
        await File.WriteAllTextAsync(nfo,"<movie>new fixture content</movie>");
        using var resumed=new SafeDeleteWorkflowService(Database,writer,new TaskLogService(Database),permanentFiles:files,orphanImageRoot:root);
        var candidates=await resumed.OrphanPageAsync(null,"Confirmed",200,0);
        var ids=candidates.Items.Select(i=>i.Id).ToArray();
        var first=await resumed.PreviewOrphanCleanAsync(new(ids));
        var second=await resumed.PreviewOrphanCleanAsync(new(ids));
        var afterCompletion=await resumed.PreviewOrphanCleanAsync(new(ids));
        Assert.NotEqual(candidates.Items.Single(i=>i.Path==nfo).IdentityTicket,first.Items.Single(i=>i.Path==nfo).IdentityTicket);
        var accepted=await Task.WhenAll(resumed.ExecuteOrphanCleanAsync(new(first.ConfirmationToken,first.Items.Count)),resumed.ExecuteOrphanCleanAsync(new(second.ConfirmationToken,second.Items.Count)));
        Assert.Equal(accepted[0].TaskId,accepted[1].TaskId);
        var partialDuplicate=await resumed.PreviewOrphanCleanAsync(new([ids[0]]));
        Assert.Equal(first.Items.Count,partialDuplicate.Items.Count);
        Assert.Equal(accepted[0].TaskId,(await resumed.ExecuteOrphanCleanAsync(new(partialDuplicate.ConfirmationToken,partialDuplicate.Items.Count))).TaskId);
        await resumed.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(accepted[0].TaskId));
            Assert.False(File.Exists(nfo));
            Assert.Equal(0,(await resumed.OrphanSummaryAsync()).Confirmed);
            Assert.Equal(0,(await resumed.OrphanSummaryAsync()).Total);
            Assert.Empty((await resumed.OrphanPageAsync(null,"Confirmed",200,0)).Items);
            var alreadyDone=await resumed.ExecuteOrphanCleanAsync(new(afterCompletion.ConfirmationToken,afterCompletion.Items.Count));
            Assert.Equal(0,alreadyDone.TaskId);
            Assert.Equal("Completed",alreadyDone.Status);
        } finally { await resumed.StopAsync(default); }
    }

    [Fact]
    public async Task ChunkedOrphanCleanupDeletesAcrossMultipleChunksAndReconcilesScanCounters()
    {
        const int count = 65;
        var paths = new List<string>(count);
        await using (var db = await Open()) {
            await using var tx = (SqliteTransaction)await db.BeginTransactionAsync();
            for (int i = 0; i < count; i++) {
                long rid = 2000 + i;
                string p = Path.Combine(root, $"chunk-orphan-{i}.jpg");
                await File.WriteAllTextAsync(p, $"orphan-{i}");
                paths.Add(p);
                await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES($id,9999,'Poster',$p,$p,'at')", ("$id", rid), ("$p", p));
            }
            await tx.CommitAsync();
        }
        using var service = PermanentService(new TestPermanentFiles());
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));
            var preview = await service.PreviewOrphanCleanAsync(new([], AllMatching: true, Kind: "Poster"));
            Assert.True(preview.Items.Count >= count);
            var clean = await service.ExecuteOrphanCleanAsync(new(preview.ConfirmationToken, preview.Items.Count));
            Assert.Equal("Completed", await AwaitDelete(clean.TaskId));
            Assert.All(paths, p => Assert.False(File.Exists(p)));
            var summary = await service.OrphanSummaryAsync();
            Assert.Equal(0, summary.Confirmed);
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task SingleProtectedPathDoesNotPoisonChunkAndFailedResourceFenceRemainsConfirmedOnRescan()
    {
        const int count = 70;
        var paths = new List<string>(count);
        await using (var db = await Open()) {
            await using var tx = (SqliteTransaction)await db.BeginTransactionAsync();
            for (int i = 0; i < count; i++) {
                long rid = 3000 + i;
                string p = Path.Combine(root, $"fence-iso-{i}.jpg");
                await File.WriteAllTextAsync(p, $"iso-{i}");
                paths.Add(p);
                await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES($id,9999,'Poster',$p,$p,'at')", ("$id", rid), ("$p", p));
            }
            await Execute(db, tx, "INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES(88001,'DeleteMedia','Failed','Failed',0,1,0,'{}','at','at')");
            await Execute(db, tx, "INSERT INTO DeleteProtections(ProtectionKey,MovieId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('movie:1',1,88001,'{}','','at')");
            await Execute(db, tx, "INSERT INTO DeleteProtectedPaths(Path,ProtectionKey) VALUES($p,'movie:1')", ("$p", paths[0]));

            await Execute(db, tx, "INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES(88002,'DeleteResources','Failed','Failed',0,1,0,'{}','at','at')");
            await Execute(db, tx, "INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('resource:3001',3001,88002,'{}','','at')");
            await Execute(db, tx, "INSERT INTO DeleteProtectedPaths(Path,ProtectionKey) VALUES($p,'resource:3001')", ("$p", paths[1]));
            await tx.CommitAsync();
        }

        using var service = PermanentService(new TestPermanentFiles());
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var summary = await service.OrphanSummaryAsync();
            Assert.Equal(1, summary.Unknown);
            Assert.True(summary.Confirmed >= count - 1);

            var unknownPage = await service.OrphanPageAsync(null, "Unknown", 100, 0);
            Assert.Single(unknownPage.Items);
            Assert.Equal(paths[0], unknownPage.Items[0].Path);

            var confirmedPage = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.Contains(confirmedPage.Items, item => item.Id == 3001 && item.Path == paths[1]);
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task CleanMissingOrphanHistoryRemovesOnlyMissingUnprotectedRowsWithoutTouchingDisk()
    {
        string missingA = Path.Combine(root, "gone-a.jpg");
        string missingB = Path.Combine(root, "gone-b.jpg");
        string missingProtected = Path.Combine(root, "gone-protected.jpg");
        string realOrphan = Path.Combine(root, "still-exists.jpg");
        await File.WriteAllTextAsync(realOrphan, "keep-me");

        await using (var db = await Open()) {
            await using var tx = (SqliteTransaction)await db.BeginTransactionAsync();
            await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES(4001,9999,'Screenshot',$p,$p,'at')", ("$p", missingA));
            await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES(4002,9999,'Screenshot',$p,$p,'at')", ("$p", missingB));
            await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES(4003,9999,'Screenshot',$p,$p,'at')", ("$p", missingProtected));
            await Execute(db, tx, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt) VALUES(4004,9999,'Poster',$p,$p,'at')", ("$p", realOrphan));
            await Execute(db, tx, "INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES(88100,'DeleteResources','Failed','Failed',0,1,0,'{}','at','at')");
            await Execute(db, tx, "INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('resource:4003',4003,88100,'{}','','at')");
            await tx.CommitAsync();
        }

        using var service = PermanentService(new TestPermanentFiles());
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var missingBefore = await service.OrphanPageAsync(null, "Missing", 100, 0);
            Assert.Equal(3, missingBefore.Total);

            OrphanMissingCleanResult cleaned = await service.CleanMissingOrphanHistoryAsync(new([], AllMatching: true));
            Assert.Equal(2, cleaned.Cleaned);
            Assert.Equal(1, cleaned.Skipped);

            Assert.True(File.Exists(realOrphan));
            var missingAfter = await service.OrphanPageAsync(null, "Missing", 100, 0);
            Assert.Equal(1, missingAfter.Total);
            Assert.Equal(4003, Assert.Single(missingAfter.Items).Id);
            var confirmedAfter = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.Contains(confirmedAfter.Items, i => i.Id == 4004);
        } finally { await service.StopAsync(default); }
    }

    private sealed class ContentIdentityFiles : IPermanentFileDeletion
    {
        public bool HasStagedFile;
        private static string Identity(string path)=>File.Exists(path)?Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))):"missing";
        public Task<PermanentFileIdentity> InspectAsync(string path,long movieId,CancellationToken token)=>Task.FromResult(new PermanentFileIdentity(Identity(path),File.Exists(path)?new FileInfo(path).Length:0));
        public Task DeleteAsync(string path,string ticket,long taskId,long movieId,CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if(Identity(path)!=ticket) throw new IOException("文件身份已改变或未经本任务删除，数据库记录已保留。");
            File.Delete(path);return Task.CompletedTask;
        }
        public Task<PermanentFileDeleteState> InspectDeleteStateAsync(string path,string ticket,long taskId,CancellationToken token) =>
            Task.FromResult(new PermanentFileDeleteState(true,HasStagedFile?"staged":null,HasStagedFile));
    }
}

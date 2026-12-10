using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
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

    [Fact]
    public async Task MissingPurgeDeleteMovieAndScreenshotReplaceManageProvenanceCleanly()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(Path.Combine(mediaStorage, "MOVIE-77"));
        string purgedPoster = Path.Combine(mediaStorage, "MOVIE-77", "MOVIE-77-poster.jpg");
        string deletedPoster = Path.Combine(mediaStorage, "MOVIE-88", "MOVIE-88-poster.jpg");
        string oldShot = Path.Combine(mediaStorage, "MOVIE-99", "MOVIE-99-screenshot-01-generated-20261122074858991.jpg");
        string newShot = Path.Combine(mediaStorage, "MOVIE-99", "MOVIE-99-screenshot-01-generated-20261125074858991.jpg");
        WriteOrphanTestJpeg(purgedPoster);
        WriteOrphanTestJpeg(deletedPoster);
        WriteOrphanTestJpeg(oldShot);
        WriteOrphanTestJpeg(newShot);
        string liveVideo = Path.Combine(root, "live-99.mp4");
        await File.WriteAllBytesAsync(liveVideo, [1, 2, 3, 4]);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(77,'MOVIE-77','Purged Missing',0,0,'pending','Test',$at,$at),
                      (88,'MOVIE-88','Direct Delete',0,0,'pending','Test',$at,$at),
                      (99,'MOVIE-99','Alive Shot',0,0,'pending','Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(77,77,NULL,'/gone/77.mp4','/gone/77.mp4','77.mp4','.mp4',4,'Video','Local',1,'Missing',$at,$at),
                      (88,88,NULL,'/gone/88.mp4','/gone/88.mp4','88.mp4','.mp4',4,'Video','Local',1,'Missing',$at,$at),
                      (99,99,NULL,$live,$live,'live-99.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,ValidationStatus,ValidatedAt,CreatedAt,UpdatedAt)
                VALUES(77,'Poster',$p77,1,'Provider','Provider',0,'Valid',$at,$at,$at),
                      (88,'Poster',$p88,1,'Provider','Provider',0,'Valid',$at,$at,$at),
                      (99,'Screenshot',$oldShot,1,'GeneratedCover','Generated',0,'Valid',$at,$at,$at);
                """, ("$live", liveVideo), ("$p77", purgedPoster), ("$p88", deletedPoster), ("$oldShot", oldShot), ("$at", at));
        }

        // 1. DeleteMovieAsync via ProductWriter retains MOVIE-88 resources with OriginalMovieId=88
        MovieDeletePreview delPreview = await writer.PreviewDeleteMovieAsync(88);
        await writer.DeleteMovieAsync(88, new(delPreview.ConfirmationToken));

        // 2. ExecuteMissingMoviesPurgeAsync retains MOVIE-77 resources with OriginalMovieId=77
        var libService = new LibraryWorkflowService(Database);
        MissingMoviesPurgePreview purgePreview = await libService.PreviewMissingMoviesPurgeAsync(new(ProtectRatedOrFavorite: false));
        Assert.Contains(purgePreview.Warnings, w => w.Contains("移动了位置"));
        await libService.ExecuteMissingMoviesPurgeAsync(new(null, null, null, null, false, purgePreview.ConfirmationToken, purgePreview.TargetDeleteCount));

        // 3. ReplaceGeneratedScreenshotsAsync removes replaced GeneratedCover file from disk
        var resolver = new MediaStoragePathResolver(Database, root, mediaStorage);
        var imgWorkflow = new ImageWorkflowService(Database, mediaStorage, resolver);
        await imgWorkflow.ReplaceGeneratedScreenshotsAsync(99, [newShot], newShot);
        Assert.False(File.Exists(oldShot));
        Assert.True(File.Exists(newShot));

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new OutOfRootBoundaryFiles(), orphanImageRoot: mediaStorage);
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));
            var confirmed = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.Contains(confirmed.Items, i => i.Path == purgedPoster && i.OriginalMovieId == 77);
            Assert.Contains(confirmed.Items, i => i.Path == deletedPoster && i.OriginalMovieId == 88);
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task SoftwareGeneratedLeftoversAutoConfirmWhileControlledPossibleAndUnknownCleanupWorkSafely()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(Path.Combine(mediaStorage, "MOVIE-77"));
        string generatedLeftover = Path.Combine(mediaStorage, "MOVIE-77", "MOVIE-77-screenshot-08-generated-20261122074858991.jpg");
        string embyGeneratedLeftover = Path.Combine(mediaStorage, "MOVIE-77", "extrafanart", "MOVIE-77-screenshot-08-generated-20261122074858992.jpg");
        string controlledUnknown = Path.Combine(mediaStorage, "mystery-user-file.jpg");
        string outsideRoot = Path.Combine(root, "outside", "outside.jpg");
        string outOfRootHistory = "/data/MediaStorage/Previews/259LUXU-1624/01.jpg";
        string protectedOutOfRoot = "/data/MediaStorage/Previews/259LUXU-1624/02.jpg";
        await File.WriteAllTextAsync(generatedLeftover, "generated");
        Directory.CreateDirectory(Path.GetDirectoryName(embyGeneratedLeftover)!);
        await File.WriteAllTextAsync(embyGeneratedLeftover, "generated-emby");
        await File.WriteAllTextAsync(controlledUnknown, "controlled-possible");
        Directory.CreateDirectory(Path.GetDirectoryName(outsideRoot)!);
        await File.WriteAllTextAsync(outsideRoot, "outside");

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(770,'HIST-770','Hist',0,0,'pending','Test',$at,$at);
                INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt)
                VALUES(6001,NULL,'Image',$outPath,$outPath,$at),
                      (6002,771,'Preview',$unknown1,$unknown1,$at),
                      (6003,NULL,'Preview',$unknown2,$unknown2,$at),
                      (6004,NULL,'Preview',$unknown3,$unknown3,$at);
                INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt)
                VALUES(88200,'DeleteResources','Failed','Failed',0,1,0,'{}',$at,$at),
                      (88201,'DeleteResources','Running','Running',0,1,0,'{}',$at,$at);
                INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt)
                VALUES('resource:6003',6003,88200,'{}','',$at),
                      ('resource:6004',6004,88201,'{}','',$at);
                """, ("$outPath", outsideRoot), ("$unknown1", outOfRootHistory), ("$unknown2", protectedOutOfRoot),
                    ("$unknown3", "/data/MediaStorage/Previews/259LUXU-1624/03-active.jpg"), ("$at", at));
        }

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new OutOfRootBoundaryFiles(), orphanImageRoot: mediaStorage);
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            // Generated leftover is auto-classified Confirmed even without OriginalMovieId
            var confirmed = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.Contains(confirmed.Items, i => i.Path == generatedLeftover);
            Assert.Contains(confirmed.Items, i => i.Path == embyGeneratedLeftover);

            // Arbitrary unknown file stays Possible
            var possible = await service.OrphanPageAsync(null, "Possible", 100, 0);
            long insidePossibleId = possible.Items.Single(i => i.Path == controlledUnknown).Id;
            long outsidePossibleId = possible.Items.Single(i => i.Path == outsideRoot).Id;

            // Default preview still rejects Possible; AllowControlledPossible allows inside root only
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewOrphanCleanAsync(new([insidePossibleId])));
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.PreviewOrphanCleanAsync(new([outsidePossibleId], AllowControlledPossible: true)));

            OrphanCleanPreview controlledPreview = await service.PreviewOrphanCleanAsync(new([insidePossibleId], AllowControlledPossible: true));
            Assert.Single(controlledPreview.Items);
            SafeDeleteLaunchResult cleanTask = await service.ExecuteOrphanCleanAsync(new(controlledPreview.ConfirmationToken, controlledPreview.Items.Count));
            Assert.Equal("Completed", await AwaitDelete(cleanTask.TaskId));
            Assert.False(File.Exists(controlledUnknown));
            Assert.True(File.Exists(outsideRoot));

            // Non-existent historical Unknown rows (6002 even with historical deleted OriginalMovieId=771, and 6003 with stale Failed fence)
            // are cleaned from DB safely, while 6004 protected by an active Running task stays skipped.
            var unknownBefore = await service.OrphanPageAsync(null, "Unknown", 100, 0);
            Assert.Contains(unknownBefore.Items, i => i.Id == 6002);
            OrphanMissingCleanResult unknownClean = await service.CleanMissingOrphanHistoryAsync(new([6002, 6003, 6004], Classification: "Unknown"));
            Assert.Equal(2, unknownClean.Cleaned);
            Assert.Equal(1, unknownClean.Skipped);
            var unknownAfter = await service.OrphanPageAsync(null, "Unknown", 100, 0);
            Assert.DoesNotContain(unknownAfter.Items, i => i.Id == 6002);
            Assert.DoesNotContain(unknownAfter.Items, i => i.Id == 6003);
            Assert.Contains(unknownAfter.Items, i => i.Id == 6004);
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task OrphanScanIgnoresDanglingChildRowsAndShowsLiveReferenceProvenance()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(mediaStorage);
        string danglingShot = Path.Combine(mediaStorage, "dangling.jpg");
        string sharedNfo = Path.Combine(mediaStorage, "SHARED-001.nfo");
        await File.WriteAllTextAsync(danglingShot, "dangling");
        await File.WriteAllTextAsync(sharedNfo, "<movie/>");

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, "PRAGMA foreign_keys = OFF;");
            await Execute(db, """
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,ValidationStatus,ValidatedAt,CreatedAt,UpdatedAt)
                VALUES(999888,'Poster',$dangling,1,'Legacy','Legacy',0,'Valid',$at,$at,$at);
                UPDATE Movies SET Code='KEEP-SHARED', NfoPath=$shared WHERE Id=1;
                INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt)
                VALUES(7001,NULL,'NFO',$shared,$shared,$at);
                """, ("$dangling", danglingShot), ("$shared", sharedNfo), ("$at", at));
        }

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new OutOfRootBoundaryFiles(), orphanImageRoot: mediaStorage);
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var possible = await service.OrphanPageAsync(null, "Possible", 100, 0);
            Assert.Contains(possible.Items, i => i.Path == danglingShot);

            var referenced = await service.OrphanPageAsync(null, "Referenced", 100, 0);
            OrphanResourceItem sharedItem = Assert.Single(referenced.Items, i => i.Path == sharedNfo);
            Assert.Contains("KEEP-SHARED", sharedItem.Reason);
            Assert.Contains("NFO路径", sharedItem.Reason);
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task OrphanScan_ClassifiesDanglingNfoReferenceAsMissing_AndCleanMissingDetachesPointerWithoutDeletingMovie()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(mediaStorage);
        string danglingNfo = Path.Combine(root, "missing-nfo-dir", "DEMO-404.nfo");
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open()) {
            await Execute(db, """
                UPDATE Movies SET Code='DEMO-404', NfoPath=$dangling WHERE Id=1;
                INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,CreatedAt,UpdatedAt)
                VALUES(1,$dangling,'Scraped',0,$at,$at);
                INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt)
                VALUES(7101,1,'NFO',$dangling,$dangling,$at);
                """, ("$dangling", danglingNfo), ("$at", at));
        }

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new OutOfRootBoundaryFiles(), orphanImageRoot: mediaStorage);
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var referenced = await service.OrphanPageAsync(null, "Referenced", 100, 0);
            Assert.DoesNotContain(referenced.Items, i => i.Path == danglingNfo);

            var missing = await service.OrphanPageAsync(null, "Missing", 100, 0);
            OrphanResourceItem deadItem = Assert.Single(missing.Items, i => i.Path == danglingNfo);
            Assert.Equal("Missing", deadItem.Classification);

            OrphanMissingCleanResult cleaned = await service.CleanMissingOrphanHistoryAsync(new([deadItem.Id], Classification: "Missing"));
            Assert.Equal(1, cleaned.Cleaned);
            Assert.Equal(0, cleaned.Skipped);

            await using var verify = await Open();
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
            Assert.True(string.IsNullOrEmpty(await Text(verify, "SELECT NfoPath FROM Movies WHERE Id=1")));
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM NfoDocuments WHERE MovieId=1"));
            Assert.Equal("Deleted", await Text(verify, "SELECT Classification FROM RetainedResources WHERE Id=7101"));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task OrphanScan_IncludesConfiguredMediaStorageRoot()
    {
        string defaultStorage = Path.Combine(root, "DefaultStorage");
        string customStorage = Path.Combine(root, "CustomMediaStorage");
        Directory.CreateDirectory(defaultStorage);
        Directory.CreateDirectory(customStorage);
        string extraAsset = Path.Combine(customStorage, "MOVIE-909", "MOVIE-909-poster-generated-20261201120000.jpg");
        WriteOrphanTestJpeg(extraAsset);

        var resolver = new MediaStoragePathResolver(Database, root, runtimeRootOverride: customStorage);
        using var service = new SafeDeleteWorkflowService(
            Database,
            writer,
            new TaskLogService(Database),
            permanentFiles: new OutOfRootBoundaryFiles(),
            orphanImageRoot: defaultStorage,
            mediaStorageResolver: resolver);
        await service.StartAsync(default);
        try {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var confirmed = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.Contains(confirmed.Items, i => string.Equals(Path.GetFullPath(i.Path!), Path.GetFullPath(extraAsset), StringComparison.OrdinalIgnoreCase));
        } finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task OrphanScan_ExcludesInternalCacheAndReactivatesDeletedPathKey()
    {
        string storageRoot = Path.Combine(root, "CacheExclusionStorage");
        Directory.CreateDirectory(storageRoot);
        string cacheFile = Path.Combine(storageRoot, ".lmm-cache", "thumbs", "101-poster.webp");
        WriteOrphanTestJpeg(cacheFile);
        string reactivatedAsset = Path.Combine(storageRoot, "MOVIE-910", "MOVIE-910-poster-generated-20261202000000.jpg");
        WriteOrphanTestJpeg(reactivatedAsset);
        string reactivatedKey = Path.GetFullPath(reactivatedAsset);

        await using (var db = await Open())
        {
            await Execute(db, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,Classification,UpdatedAt) VALUES(8801,NULL,'Poster',$path,$key,'Deleted','at')", ("$path", reactivatedAsset), ("$key", reactivatedKey));
        }

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new TestPermanentFiles(), orphanImageRoot: storageRoot);
        await service.StartAsync(default);
        try
        {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var confirmed = await service.OrphanPageAsync(null, "Confirmed", 100, 0);
            Assert.DoesNotContain(confirmed.Items, i => string.Equals(Path.GetFullPath(i.Path!), Path.GetFullPath(cacheFile), StringComparison.OrdinalIgnoreCase));
            Assert.Contains(confirmed.Items, i => string.Equals(Path.GetFullPath(i.Path!), reactivatedKey, StringComparison.OrdinalIgnoreCase));
        }
        finally { await service.StopAsync(default); }
    }

    [Fact]
    public async Task CleanMissingOrphanHistory_ClearsStaleTerminalDeleteProtectionAndCleansUnknown()
    {
        string danglingPath = Path.Combine(root, "gone-unknown.jpg");
        string danglingKey = Path.GetFullPath(danglingPath);
        await using (var db = await Open())
        {
            await Execute(db, "INSERT INTO Tasks(Id,TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt) VALUES(9101,'DeleteResources','Completed','Completed',1,1,1,'{}','at','at')");
            await Execute(db, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,Classification,UpdatedAt) VALUES(9201,NULL,'Poster',$path,$key,'Unknown','at')", ("$path", danglingPath), ("$key", danglingKey));
            await Execute(db, "INSERT INTO OrphanResourceScan(Id,Status,CompletedTaskId,CompletedAt,Unknown) VALUES(1,'Completed',9100,'at',1) ON CONFLICT(Id) DO UPDATE SET Status='Completed',CompletedTaskId=9100,CompletedAt='at',Unknown=1");
            await Execute(db, "INSERT INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES(9100,9201,'Unknown','stale-unknown',128,'ticket-9201')");
            await Execute(db, "INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt) VALUES('prot-stale-9201',9201,9101,'{}','','at')");
            await Execute(db, "INSERT INTO DeleteProtectedPaths(ProtectionKey,Path) VALUES('prot-stale-9201',$path)", ("$path", danglingKey));
        }

        using var service = PermanentService(new TestPermanentFiles());
        OrphanMissingCleanResult cleaned = await service.CleanMissingOrphanHistoryAsync(new([9201], Classification: "Unknown"));
        Assert.Equal(1, cleaned.Cleaned);
        Assert.Equal(0, cleaned.Skipped);

        await using var verify = await Open();
        Assert.Equal("Deleted", await Text(verify, "SELECT Classification FROM RetainedResources WHERE Id=9201"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtections WHERE ProtectionKey='prot-stale-9201'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM DeleteProtectedPaths WHERE ProtectionKey='prot-stale-9201'"));
    }

    [Fact]
    public async Task ActionableFilterReturnsConfirmedPossibleAndUnknownExcludingReferenced()
    {
        string mediaStorage = Path.Combine(root, "ActionableStorage");
        Directory.CreateDirectory(mediaStorage);
        string confirmedFile = Path.Combine(mediaStorage, "MOVIE-950", "MOVIE-950-poster-generated-20261202000001.jpg");
        string possibleFile = Path.Combine(mediaStorage, "mystery-orphan.jpg");
        string sharedRef = Path.Combine(mediaStorage, "KEEP-REF.nfo");
        WriteOrphanTestJpeg(confirmedFile);
        WriteOrphanTestJpeg(possibleFile);
        await File.WriteAllTextAsync(sharedRef, "<movie/>");

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await Open())
        {
            await Execute(db, """
                UPDATE Movies SET Code='KEEP-REF', NfoPath=$ref WHERE Id=1;
                INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,UpdatedAt)
                VALUES(9501,NULL,'NFO',$ref,$ref,$at),
                      (9502,999,'Preview','/data/MediaStorage/Previews/missing-9502.jpg','/data/MediaStorage/Previews/missing-9502.jpg',$at);
                """, ("$ref", sharedRef), ("$at", at));
        }

        using var service = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new OutOfRootBoundaryFiles(), orphanImageRoot: mediaStorage);
        await service.StartAsync(default);
        try
        {
            var scan = await service.StartOrphanScanAsync();
            Assert.Equal("Completed", await AwaitDelete(scan.TaskId));

            var actionable = await service.OrphanPageAsync(null, "actionable", 100, 0);
            Assert.Contains(actionable.Items, i => i.Path == confirmedFile && i.Classification == "Confirmed");
            Assert.Contains(actionable.Items, i => i.Path == possibleFile && i.Classification == "Possible");
            Assert.Contains(actionable.Items, i => i.Id == 9502 && i.Classification == "Unknown");
            Assert.DoesNotContain(actionable.Items, i => i.Path == sharedRef || i.Classification == "Referenced");

            OrphanCleanPreview preview = await service.PreviewOrphanCleanAsync(new([], AllMatching: true, IncludeAllActionable: true));
            Assert.Contains(preview.Items, i => i.Path == confirmedFile);
            Assert.Contains(preview.Items, i => i.Path == possibleFile);
            Assert.DoesNotContain(preview.Items, i => i.Path == sharedRef);

            SafeDeleteLaunchResult exec = await service.ExecuteOrphanCleanAsync(new(preview.ConfirmationToken, preview.Items.Count));
            Assert.Equal("Completed", await AwaitDelete(exec.TaskId));
            Assert.False(File.Exists(confirmedFile));
            Assert.False(File.Exists(possibleFile));
            Assert.True(File.Exists(sharedRef));
        }
        finally { await service.StopAsync(default); }
    }

    private static void WriteOrphanTestJpeg(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.SteelBlue);
        using SKImage img = SKImage.FromBitmap(bitmap);
        using SKData data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, data.ToArray());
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

    private sealed class OutOfRootBoundaryFiles : IPermanentFileDeletion
    {
        private readonly TestPermanentFiles inner = new();
        private static bool IsOutOfRoot(string path) => path.StartsWith("/data/", StringComparison.OrdinalIgnoreCase);
        public Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token) =>
            IsOutOfRoot(path)
                ? Task.FromException<PermanentFileIdentity>(new UnauthorizedAccessException("文件不属于已授权媒体目录或应用图片目录。"))
                : inner.InspectAsync(path, movieId, token);
        public Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token) =>
            IsOutOfRoot(path)
                ? Task.FromException(new UnauthorizedAccessException("文件不属于已授权媒体目录或应用图片目录。"))
                : inner.DeleteAsync(path, ticket, taskId, movieId, token);
    }
}

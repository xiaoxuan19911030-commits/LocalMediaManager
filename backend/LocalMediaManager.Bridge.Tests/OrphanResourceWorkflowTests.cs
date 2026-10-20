using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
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
        using var service=new SafeDeleteWorkflowService(Database,writer,new TaskLogService(Database),ratings,permanentFiles:files,orphanImageRoot:root);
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
        using var resumed=new SafeDeleteWorkflowService(Database,writer,new TaskLogService(Database),ratings,permanentFiles:files,orphanImageRoot:root);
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

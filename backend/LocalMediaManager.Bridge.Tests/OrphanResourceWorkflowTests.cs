using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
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
        await resumed.RetryAsync(cleanupId);await resumed.StartAsync(default);
        try {
            Assert.Equal("Completed",await AwaitDelete(cleanupId)); Assert.False(File.Exists(nfo));
            await using var db=await Open();Assert.Equal(0,await Scalar(db,"SELECT COUNT(*) FROM DeleteProtections"));
        } finally { await resumed.StopAsync(default); }
    }
}

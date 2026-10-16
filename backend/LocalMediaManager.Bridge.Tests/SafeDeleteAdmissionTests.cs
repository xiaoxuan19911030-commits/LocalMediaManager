using LocalMediaManager.Bridge;
using Xunit;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    [Fact]
    public async Task DeletionDoesNotWaitForUnrelatedMediaWriter()
    {
        await using (var db = await Open())
            await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1000,'KEEP','Other',0,0,'pending','Test','at','at')");
        using var service = PermanentService(new TestPermanentFiles());
        var preview = await service.PreviewAsync(new([1], "permanent"));
        var launch = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        using var unrelated = await MediaMutationGuard.EnterAsync(Database, 1000, [System.IO.Path.Combine(root, "unrelated.mp4")], default);
        await service.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitDelete(launch.TaskId).WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.False(System.IO.File.Exists(media));
            Assert.Empty(System.IO.Directory.EnumerateFiles(root, "movie-delete-LocalMediaManager.db", System.IO.SearchOption.AllDirectories));
        } finally {
            unrelated.Dispose();
            await service.StopAsync(default);
        }
    }

    [Fact]
    public async Task SelectedWriterIsRejectedQuicklyWithoutDroppingMovieAndCanRetry()
    {
        using var service = PermanentService(new TestPermanentFiles());
        var preview = await service.PreviewAsync(new([1], "permanent"));
        var launch = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        using var selected = await MediaMutationGuard.EnterAsync(Database, null, [media], default);
        await service.StartAsync(default);
        try {
            Assert.Equal("Failed", await AwaitDelete(launch.TaskId).WaitAsync(TimeSpan.FromSeconds(3)));
            Assert.True(System.IO.File.Exists(media));
            await using (var db = await Open()) {
                Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
                Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM DeleteProtections"));
                Assert.Contains("正在写入", await Text(db, "SELECT ErrorMessage FROM Tasks WHERE Id=$id", ("$id", launch.TaskId)));
            }
            selected.Dispose();
            await service.RetryAsync(launch.TaskId);
            Assert.Equal("Completed", await AwaitDelete(launch.TaskId));
        } finally { selected.Dispose(); await service.StopAsync(default); }
    }

    [Fact]
    public async Task ScopedAdmissionCancelsWithoutLeakingPreviouslyAcquiredLocks()
    {
        using var held = await MediaMutationGuard.EnterAsync(Database, 1, [media], default);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(60));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => MediaMutationGuard.DeletionAdmissionAsync(Database, 1, [media], timeout.Token));
        held.Dispose();
        using var acquired = await MediaMutationGuard.DeletionAdmissionAsync(Database, 1, [media], default);
    }
}

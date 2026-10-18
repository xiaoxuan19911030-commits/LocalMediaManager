using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    [Fact]
    public async Task HistoryRemainsVisibleUntilExplicitOpeningCleanup()
    {
        await using (var db = await Open()) {
            foreach (var status in new[] { "Completed", "Failed", "CompletedWithErrors", "Running", "Pending" })
                await Execute(db, "INSERT INTO Tasks(TaskType,Status,TotalItems,CompletedItems,CreatedAt,CompletedAt,UpdatedAt) VALUES('DeleteMedia',$status,1,1,'2000-01-01',$ended,'2000-01-01')",
                    ("$status", status), ("$ended", DateTimeOffset.UtcNow.AddHours(-3).ToString("O")));
            await Execute(db, "INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt) VALUES(1,'Error','keep diagnosis','2000-01-01')");
        }
        for (int restart = 0; restart < 2; restart++) {
            var page = await ProductReader.ReadTasksPageAsync(Database, 50, 0);
            Assert.Equal(5, page.Total);
            Assert.Equal(5, page.Counts.Sum(count => count.Count));
            Assert.Equal(5, (await ProductReader.ReadTasksAsync(Database)).Count);
        }
        Assert.Single(await ProductReader.ReadTaskLogsAsync(Database, 1, 20));
        await using var verify = await Open();
        Assert.Equal(5, await Scalar(verify, "SELECT COUNT(*) FROM Tasks"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Movies"));
        Assert.True(File.Exists(media)); Assert.True(File.Exists(nfo));
    }

    [Fact]
    public async Task OldFailedTaskRemainsVisibleWithRecoveryReceiptsAndCanRetry()
    {
        var files = new TestPermanentFiles { FailPath = media };
        using var service = PermanentService(files);
        var preview = await service.PreviewAsync(new([1], "permanent"));
        var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
        await service.StartAsync(default);
        try {
            Assert.Equal("Failed", await AwaitDelete(task.TaskId));
            await using (var db = await Open()) {
                await Execute(db, "UPDATE Tasks SET CompletedAt=$at WHERE Id=$id", ("$at", DateTimeOffset.UtcNow.AddHours(-3).ToString("O")), ("$id", task.TaskId));
                Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=$id", ("$id", task.TaskId)));
            }
            Assert.Single((await ProductReader.ReadTasksPageAsync(Database, 50, 0)).Items);
            Assert.Equal(1, (await service.ReadDeleteStateAsync(task.TaskId)).Failed);
            files.FailPath = null;
            await service.RetryAsync(task.TaskId);
            Assert.Equal("Completed", await AwaitDelete(task.TaskId));
            Assert.Single((await ProductReader.ReadTasksPageAsync(Database, 50, 0)).Items);
            Assert.False(File.Exists(media)); Assert.True(File.Exists(nfo));
        } finally { await service.StopAsync(default); }
    }
}

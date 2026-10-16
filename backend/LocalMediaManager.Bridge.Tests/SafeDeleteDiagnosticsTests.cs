using System.IO.Compression;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class SafeDeleteWorkflowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DeleteStagesExportActualFileOutcomeWithoutPaths(bool fail)
    {
        using var diagnostics = new PerformanceDiagnosticsService(root, Database);
        await diagnostics.StartAsync(new("test", null, null, null));
        PerformanceDiagnosticsRuntime.Service = diagnostics;
        using var service = PermanentService(new TestPermanentFiles { DelayMs = 60, FailPath = fail ? media : null });
        try {
            var preview = await service.PreviewAsync(new([1], "permanent"));
            var task = await service.ExecuteAsync(new SafeDeletePreviewCommand([1], "permanent"), new(preview.ConfirmationToken, true, 1, true));
            await service.StartAsync(default);
            Assert.Equal(fail ? "Failed" : "Completed", await AwaitDelete(task.TaskId));
            await service.StopAsync(default);
            diagnostics.Stop();
            using var zip = ZipFile.OpenRead(diagnostics.CreateExport(false).Path);
            string events = string.Join('\n', zip.Entries.Where(e => e.FullName.StartsWith("performance-") && e.FullName.EndsWith(".log")).Select(e => {
                using var reader = new StreamReader(e.Open()); return reader.ReadToEnd();
            }));
            Assert.Contains("DELETE_ACCEPTANCE", events);
            Assert.Contains("DELETE_QUEUE_WAIT", events);
            Assert.Contains("DELETE_PREPARE_TRANSACTION", events);
            Assert.Contains("DELETE_FILE", events);
            Assert.Contains("DELETE_RESULT", events);
            Assert.Contains("lockWaitMs", events);
            Assert.Contains("transactionMs", events);
            Assert.Contains($"delete-task-{task.TaskId}", events);
            Assert.DoesNotContain(media, events);
            using var fileEvent = JsonDocument.Parse(Assert.Single(events.Split('\n'), line => line.Contains("\"stage\":\"DELETE_FILE\"")));
            Assert.Equal(fail ? "Failed" : "Success", fileEvent.RootElement.GetProperty("result").GetString());
            Assert.True(fileEvent.RootElement.GetProperty("durationMs").GetDouble() >= 50, "Measured duration includes the actual delayed file operation.");
            if (fail) {
                Assert.Contains("UnauthorizedAccessException", events);
                Assert.Contains("isolated permission denied", events);
                Assert.Contains("\"failedStage\":\"FileDelete\"", events);
                Assert.DoesNotContain("DELETE_FINAL_TRANSACTION", events);
                Assert.True(File.Exists(media));
            } else {
                Assert.Contains("DELETE_FINAL_TRANSACTION", events);
                Assert.False(File.Exists(media));
            }
        } finally {
            await service.StopAsync(default);
            PerformanceDiagnosticsRuntime.Service = null;
        }
    }

    [Fact]
    public async Task DeleteDiagnosticIncludesNativeErrorAndRemovesCredentials()
    {
        using var diagnostics = new PerformanceDiagnosticsService(root, Database);
        await diagnostics.StartAsync(new("test", null, null, null));
        PerformanceDiagnosticsRuntime.Service = diagnostics;
        try {
            using (var stage = new DeleteDiagnosticStage("DELETE_MOVIE", 1, 1))
                stage.Failed(new IOException("permission denied token=never-export-me Authorization: Bearer hidden-bearer", new System.ComponentModel.Win32Exception(13)), "FileDelete");
            diagnostics.Stop();
            string events = File.ReadAllText(diagnostics.Status().RecentDiagnosticFile!);
            Assert.Contains("\"nativeErrorCode\":13", events);
            Assert.Contains("permission denied", events);
            Assert.Contains("FileDelete", events);
            Assert.DoesNotContain("never-export-me", events);
            Assert.DoesNotContain("hidden-bearer", events);
        } finally { PerformanceDiagnosticsRuntime.Service = null; }
    }
}

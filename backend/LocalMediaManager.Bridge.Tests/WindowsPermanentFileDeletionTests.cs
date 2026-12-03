using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class WindowsPermanentFileDeletionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-win-perm-delete-tests", Guid.NewGuid().ToString("N"));

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [Fact]
    public async Task InspectAndDelete_VerifiesIdentityBlocksModifiedFileAndDeletesAtomically()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(root);
        var deleter = new WindowsPermanentFileDeletion([root]);

        string changed = Path.Combine(root, "receipt-changed.jpg");
        await File.WriteAllTextAsync(changed, "original-content");
        PermanentFileIdentity oldIdentity = await deleter.InspectAsync(changed, 1, CancellationToken.None);
        Assert.NotEqual("missing", oldIdentity.Ticket);
        Assert.Equal("original-content".Length, oldIdentity.Size);

        await File.WriteAllTextAsync(changed, "replaced-content-v2");
        PermanentFileIdentity current = await deleter.InspectAsync(changed, 1, CancellationToken.None);
        Assert.NotEqual(oldIdentity.Ticket, current.Ticket);

        IOException mismatch = await Assert.ThrowsAsync<IOException>(() =>
            deleter.DeleteAsync(changed, oldIdentity.Ticket, 301, 1, CancellationToken.None));
        Assert.Contains("文件身份已改变", mismatch.Message);
        Assert.Equal("replaced-content-v2", await File.ReadAllTextAsync(changed));

        string deletable = Path.Combine(root, "receipt-done.jpg");
        await File.WriteAllTextAsync(deletable, "delete me");
        PermanentFileIdentity deleteIdentity = await deleter.InspectAsync(deletable, 1, CancellationToken.None);
        await deleter.DeleteAsync(deletable, deleteIdentity.Ticket, 302, 1, CancellationToken.None);
        Assert.False(File.Exists(deletable));
        Assert.DoesNotContain(Directory.EnumerateFileSystemEntries(root).Select(Path.GetFileName),
            name => name!.StartsWith(".lmm-delete", StringComparison.OrdinalIgnoreCase));

        // Repeated delete is idempotent and leaves state conclusive with no staging artifacts.
        await deleter.DeleteAsync(deletable, deleteIdentity.Ticket, 302, 1, CancellationToken.None);
        PermanentFileDeleteState state = await deleter.InspectDeleteStateAsync(deletable, deleteIdentity.Ticket, 302, CancellationToken.None);
        Assert.True(state.IsConclusive);
        Assert.False(state.HasStagedFile);
    }

    [Fact]
    public async Task BoundaryChecks_RejectOutsideRootTraversalSystemRootsDirectoryReadOnlyAndLockedFiles()
    {
        if (!OperatingSystem.IsWindows()) return;
        string authorizedDir = Path.Combine(root, "authorized");
        string outsideDir = Path.Combine(root, "outside");
        Directory.CreateDirectory(authorizedDir);
        Directory.CreateDirectory(outsideDir);

        var deleter = new WindowsPermanentFileDeletion([authorizedDir]);

        string outsideFile = Path.Combine(outsideDir, "secret.mp4");
        await File.WriteAllTextAsync(outsideFile, "outside");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            deleter.InspectAsync(outsideFile, 1, CancellationToken.None));

        string traversal = Path.Combine(authorizedDir, "..", "outside", "secret.mp4");
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            deleter.InspectAsync(traversal, 1, CancellationToken.None));

        string? sysRoot = Path.GetPathRoot(Environment.SystemDirectory);
        Assert.False(WindowsPermanentFileDeletion.TryNormalizeAuthorizedRoot(sysRoot, out _));
        Assert.False(WindowsPermanentFileDeletion.TryNormalizeAuthorizedRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows), out _));
        Assert.False(WindowsPermanentFileDeletion.TryNormalizeAuthorizedRoot(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), out _));
        if (!string.IsNullOrEmpty(sysRoot))
            Assert.False(WindowsPermanentFileDeletion.TryNormalizeAuthorizedRoot(Path.Combine(sysRoot, "Users"), out _));
        string docsStorage = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Local Media Manager", "MediaStorage");
        Assert.True(WindowsPermanentFileDeletion.TryNormalizeAuthorizedRoot(docsStorage, out _));

        string subDir = Path.Combine(authorizedDir, "subdir");
        Directory.CreateDirectory(subDir);
        IOException dirError = await Assert.ThrowsAsync<IOException>(() =>
            deleter.InspectAsync(subDir, 1, CancellationToken.None));
        Assert.Contains("文件夹", dirError.Message);

        string readonlyFile = Path.Combine(authorizedDir, "readonly.mp4");
        await File.WriteAllTextAsync(readonlyFile, "readonly");
        PermanentFileIdentity roIdentity = await deleter.InspectAsync(readonlyFile, 1, CancellationToken.None);
        File.SetAttributes(readonlyFile, FileAttributes.ReadOnly);
        try
        {
            IOException roError = await Assert.ThrowsAsync<IOException>(() =>
                deleter.DeleteAsync(readonlyFile, roIdentity.Ticket, 401, 1, CancellationToken.None));
            Assert.True(roError.Message.Contains("只读") || roError.Message.Contains("权限"));
            Assert.True(File.Exists(readonlyFile));
        }
        finally
        {
            File.SetAttributes(readonlyFile, FileAttributes.Normal);
        }

        string lockedFile = Path.Combine(authorizedDir, "locked.mp4");
        await File.WriteAllTextAsync(lockedFile, "playing");
        PermanentFileIdentity lockIdentity = await deleter.InspectAsync(lockedFile, 1, CancellationToken.None);
        await using (var holder = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            IOException lockError = await Assert.ThrowsAsync<IOException>(() =>
                deleter.DeleteAsync(lockedFile, lockIdentity.Ticket, 402, 1, CancellationToken.None));
            Assert.Contains("占用", lockError.Message);
        }
        Assert.True(File.Exists(lockedFile));
    }

    [Fact]
    public async Task HardlinkAndDirectoryJunction_AreRejected()
    {
        if (!OperatingSystem.IsWindows()) return;
        string authorizedDir = Path.Combine(root, "authorized");
        string outsideTarget = Path.Combine(root, "outside-target");
        Directory.CreateDirectory(authorizedDir);
        Directory.CreateDirectory(outsideTarget);

        string source = Path.Combine(authorizedDir, "origin.mp4");
        string hardlink = Path.Combine(authorizedDir, "hardlink.mp4");
        await File.WriteAllTextAsync(source, "video-bytes");
        Assert.True(CreateHardLinkW(hardlink, source, IntPtr.Zero));

        var deleter = new WindowsPermanentFileDeletion([authorizedDir]);
        IOException hardlinkError = await Assert.ThrowsAsync<IOException>(() =>
            deleter.InspectAsync(source, 1, CancellationToken.None));
        Assert.Contains("多硬链接", hardlinkError.Message);

        string victimOutside = Path.Combine(outsideTarget, "victim.mp4");
        await File.WriteAllTextAsync(victimOutside, "keep-me");
        string junctionPath = Path.Combine(authorizedDir, "escape-junction");
        using (Process? proc = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junctionPath}\" \"{outsideTarget}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        }))
        {
            Assert.NotNull(proc);
            await proc!.WaitForExitAsync();
            Assert.Equal(0, proc.ExitCode);
        }

        string escapedFile = Path.Combine(junctionPath, "victim.mp4");
        IOException junctionError = await Assert.ThrowsAsync<IOException>(() =>
            deleter.InspectAsync(escapedFile, 2, CancellationToken.None));
        Assert.Contains("符号链接或目录联接点", junctionError.Message);
        Assert.True(File.Exists(victimOutside));
    }

    [Fact]
    public async Task EndToEnd_SafeDeleteBatchAndOrphanResourceScanCleanup_WorkWithWindowsEngine()
    {
        if (!OperatingSystem.IsWindows()) return;
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string dbPath = Path.Combine(root, "data", "LocalMediaManager.db");
        string libraryDir = Path.Combine(root, "LibraryA");
        string imageRoot = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(libraryDir);
        Directory.CreateDirectory(imageRoot);

        string video1 = Path.Combine(libraryDir, "ABC-001.mp4");
        string video2 = Path.Combine(libraryDir, "ABC-002.mp4");
        await File.WriteAllBytesAsync(video1, new byte[128]);
        await File.WriteAllBytesAsync(video2, new byte[256]);

        string orphanDir = Path.Combine(imageRoot, "MOVIE-999");
        Directory.CreateDirectory(orphanDir);
        string orphanPoster = Path.Combine(orphanDir, "MOVIE-999-poster-generated-20261203120000.jpg");
        await File.WriteAllBytesAsync(orphanPoster, new byte[64]);

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE AppSettings SET ValueJson=$imgRoot WHERE Key='mediaStorage.rootPath';

                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'Main', 'Standard', $now, $now);

                INSERT INTO LibraryFolders(Id, LibraryId, FolderPath, NormalizedPath, CreatedAt, UpdatedAt)
                VALUES(1, 1, $libDir, $libNorm, $now, $now);

                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(101, 'ABC-001', 'First Movie', 100, 0, 'Unmatched', $now, $now, $now),
                      (102, 'ABC-002', 'Second Movie', 100, 0, 'Unmatched', $now, $now, $now);

                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(201, 101, 1, $v1, $v1Norm, 'ABC-001.mp4', '.mp4', 128, 'Video', 'Local', 1, 'Present', 100, $now, $now, $now),
                      (202, 102, 1, $v2, $v2Norm, 'ABC-002.mp4', '.mp4', 256, 'Video', 'Local', 1, 'Present', 100, $now, $now, $now);
                """;
            cmd.Parameters.AddWithValue("$imgRoot", JsonSerializer.Serialize(imageRoot));
            cmd.Parameters.AddWithValue("$libDir", libraryDir);
            cmd.Parameters.AddWithValue("$libNorm", libraryDir.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$v1", video1);
            cmd.Parameters.AddWithValue("$v1Norm", video1.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$v2", video2);
            cmd.Parameters.AddWithValue("$v2Norm", video2.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var mediaStorage = new MediaStoragePathResolver(dbPath, root, imageRoot);
        var permanentFiles = new WindowsPermanentFileDeletion(dbPath, imageRoot, mediaStorage);

        // Verify InspectBatchAsync preserves exact input path keys (lowercase drive / forward slashes).
        string forwardLower = video1.Replace('\\', '/').ToLowerInvariant();
        var batchInspect = await permanentFiles.InspectBatchAsync([(forwardLower, 101L)], CancellationToken.None);
        Assert.True(batchInspect.ContainsKey(forwardLower));
        Assert.Null(batchInspect[forwardLower].Error);
        Assert.Equal(128L, batchInspect[forwardLower].Identity?.Size);

        var writer = new ProductWriter(dbPath);
        var service = new SafeDeleteWorkflowService(
            dbPath,
            writer,
            new TaskLogService(dbPath),
            permanentFiles: permanentFiles,
            orphanImageRoot: imageRoot,
            autoCleanupManagedResources: false,
            mediaStorageResolver: mediaStorage);

        await service.StartAsync(CancellationToken.None);
        try
        {
            // 1. Batch permanent delete across 2 movies
            var previewCommand = new SafeDeletePreviewCommand([101, 102], "permanent", DeleteDatabaseInfo: true);
            SafeDeletePreview preview = await service.PreviewAsync(previewCommand, CancellationToken.None);
            Assert.Equal("permanent", preview.Mode);
            Assert.Equal(2, preview.MovieCount);

            SafeDeleteLaunchResult deleteLaunch = await service.ExecuteAsync(
                previewCommand,
                new SafeDeleteExecuteCommand(preview.ConfirmationToken, ConfirmOriginalMedia: true, ConfirmCount: 2, AllowPermanentDelete: true),
                CancellationToken.None);
            string finishedDeleteStatus = await WaitForTaskAsync(dbPath, deleteLaunch.TaskId);
            Assert.Equal("Completed", finishedDeleteStatus);
            Assert.False(File.Exists(video1));
            Assert.False(File.Exists(video2));

            await using (var verifyConn = new SqliteConnection($"Data Source={dbPath}"))
            {
                await verifyConn.OpenAsync();
                await using var checkCmd = verifyConn.CreateCommand();
                checkCmd.CommandText = "SELECT COUNT(*) FROM Movies WHERE Id IN (101,102)";
                Assert.Equal(0L, Convert.ToInt64(await checkCmd.ExecuteScalarAsync()));
            }

            // 2. Orphan resource scan & cleanup using the same Windows controlled engine
            SafeDeleteLaunchResult scanLaunch = await service.StartOrphanScanAsync(CancellationToken.None);
            string finishedScanStatus = await WaitForTaskAsync(dbPath, scanLaunch.TaskId);
            Assert.Equal("Completed", finishedScanStatus);

            OrphanResourceSummary summary = await service.OrphanSummaryAsync(CancellationToken.None);
            Assert.True(summary.Confirmed >= 1);

            OrphanCleanPreview orphanPreview = await service.PreviewOrphanCleanAsync(
                new OrphanCleanCommand([], AllMatching: true),
                CancellationToken.None);
            Assert.Contains(orphanPreview.Items, item => string.Equals(item.Path, orphanPoster, StringComparison.OrdinalIgnoreCase));

            SafeDeleteLaunchResult cleanLaunch = await service.ExecuteOrphanCleanAsync(
                new OrphanCleanConfirm(orphanPreview.ConfirmationToken, orphanPreview.Items.Count),
                CancellationToken.None);
            string finishedCleanStatus = await WaitForTaskAsync(dbPath, cleanLaunch.TaskId);
            Assert.Equal("Completed", finishedCleanStatus);
            Assert.False(File.Exists(orphanPoster));
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<string> WaitForTaskAsync(string dbPath, long taskId)
    {
        for (int i = 0; i < 120; i++)
        {
            await using var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadOnly");
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Status FROM Tasks WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", taskId);
            string? status = (await cmd.ExecuteScalarAsync())?.ToString();
            if (status is "Completed" or "Failed" or "Cancelled" or "CompletedWithErrors")
                return status;
            await Task.Delay(50);
        }
        throw new TimeoutException($"Task {taskId} did not finish within timeout.");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            string junction = Path.Combine(root, "authorized", "escape-junction");
            if (Directory.Exists(junction)) Directory.Delete(junction, recursive: false);
        }
        catch { }
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

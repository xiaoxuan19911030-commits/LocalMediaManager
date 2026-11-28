using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ScanAllLibrariesTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-scan-all-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string MediaRootA => Path.Combine(root, "libA");
    private string MediaRootB => Path.Combine(root, "libB");
    private string OfflineRemoteRoot => Path.Combine(root, "missing-remote-share");
    private LibraryWorkflowService service = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(MediaRootA);
        Directory.CreateDirectory(MediaRootB);
        service = new LibraryWorkflowService(Database);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0010_DeletedMovieRatings.sql",
            "0015_LibraryTypesAndLocalMedia.sql", "0019_LibrarySourceAvailability.sql", "0020_MediaFileIdentity.sql",
            "0027_TaskHistoryDismissals.sql", "0031_MediaFilePartsAndFolderPaths.sql"
        })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* isolated test cleanup */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task ScanAllLibrariesCreatesUnifiedTaskAndRelinksCrossLibraryMoveWithoutMissingRecords()
    {
        string sourceFile = Path.Combine(MediaRootA, "moved-feature-film.mp4");
        await File.WriteAllBytesAsync(sourceFile, Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray());

        LibraryMutationResult libA = await service.CreateLibraryAsync(new(
            "普通库A", null, true, [new(MediaRootA)], nameof(LibraryType.Local)));
        LibraryMutationResult libB = await service.CreateLibraryAsync(new(
            "目录库B", null, true, [new(MediaRootB)], nameof(LibraryType.Folder)));

        ScanLaunchResult initialScan = await service.StartScanAllAsync(new(FullScan: false, AutoSync: false));
        Assert.True(await service.RunQueuedScanForTestsAsync(initialScan.TaskId));

        long originalMovieId;
        await using (var db = new SqliteConnection($"Data Source={Database}"))
        {
            await db.OpenAsync();
            Assert.Equal("Completed", await TextScalarAsync(db, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", initialScan.TaskId)));
            Assert.Equal(1, await ScalarAsync(db, "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$lib AND ExistsState='Present'", ("$lib", libA.Id)));
            originalMovieId = await ScalarAsync(db, "SELECT MovieId FROM MediaFiles WHERE LibraryId=$lib LIMIT 1", ("$lib", libA.Id));
            await new ProductWriter(Database).SetUserStateAsync(originalMovieId, new(true, 5, false));
        }

        TaskPageDto pageBefore = await ProductReader.ReadTasksPageAsync(Database, 10, 0, "all", "Scan");
        Assert.Contains(pageBefore.Items, task => task.Id == initialScan.TaskId && task.Name == "全部媒体库增量扫描" && task.LibraryId is null);

        // Calling StartScanAllAsync while one is already queued/active reuses the unified scan task.
        ScanLaunchResult firstFull = await service.StartScanAllAsync(new(FullScan: true, AutoSync: false));
        ScanLaunchResult reusedFull = await service.StartScanAllAsync(new(FullScan: true, AutoSync: false));
        Assert.Equal(firstFull.TaskId, reusedFull.TaskId);
        await service.CancelTaskAsync(firstFull.TaskId);

        // Physically move the file from libA root into libB subfolder.
        string destFolder = Path.Combine(MediaRootB, "系列合集");
        Directory.CreateDirectory(destFolder);
        string destFile = Path.Combine(destFolder, "moved-feature-film.mp4");
        File.Move(sourceFile, destFile);

        ScanLaunchResult rescanAll = await service.StartScanAllAsync(new(FullScan: false, AutoSync: false));
        Assert.True(await service.RunQueuedScanForTestsAsync(rescanAll.TaskId));

        await using var verify = new SqliteConnection($"Data Source={Database}");
        await verify.OpenAsync();
        Assert.Equal("Completed", await TextScalarAsync(verify, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", rescanAll.TaskId)));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM Movies"));
        Assert.Equal(0, await ScalarAsync(verify, "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$lib", ("$lib", libA.Id)));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$lib AND MovieId=$m AND ExistsState='Present' AND FolderRelativePath='系列合集/moved-feature-film.mp4'",
            ("$lib", libB.Id), ("$m", originalMovieId)));
        Assert.Equal(0, await ScalarAsync(verify, "SELECT COUNT(*) FROM MediaFiles WHERE ExistsState='Missing'"));
        Assert.Equal(5, await ScalarAsync(verify, "SELECT COALESCE(CAST(UserRating AS INTEGER), 0) FROM UserMovieState WHERE MovieId=$m", ("$m", originalMovieId)));
    }

    [Fact]
    public async Task ScanAllLibrariesSkipsOfflineRemoteLibraryWhileScanningOnlineLibraries()
    {
        string onlineFile = Path.Combine(MediaRootA, "online-clip.mp4");
        await File.WriteAllBytesAsync(onlineFile, [10, 20, 30, 40]);

        LibraryMutationResult onlineLib = await service.CreateLibraryAsync(new(
            "在线库", null, true, [new(MediaRootA)], nameof(LibraryType.Local)));
        LibraryMutationResult remoteLib = await service.CreateLibraryAsync(new(
            "离线NAS", null, true, [new(OfflineRemoteRoot)], nameof(LibraryType.Local), nameof(LibrarySourceType.RemoteMount)));

        ScanLaunchResult scanAll = await service.StartScanAllAsync(new(FullScan: false, AutoSync: false));
        Assert.True(await service.RunQueuedScanForTestsAsync(scanAll.TaskId));

        await using var db = new SqliteConnection($"Data Source={Database}");
        await db.OpenAsync();
        Assert.Equal("Completed", await TextScalarAsync(db, "SELECT Status FROM Tasks WHERE Id=$id", ("$id", scanAll.TaskId)));
        Assert.Equal("Online", await TextScalarAsync(db, "SELECT AvailabilityStatus FROM Libraries WHERE Id=$id", ("$id", onlineLib.Id)));
        Assert.Equal("Offline", await TextScalarAsync(db, "SELECT AvailabilityStatus FROM Libraries WHERE Id=$id", ("$id", remoteLib.Id)));
        Assert.Equal(1, await ScalarAsync(db, "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$lib AND ExistsState='Present'", ("$lib", onlineLib.Id)));
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> TextScalarAsync(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToString(await command.ExecuteScalarAsync()) ?? string.Empty;
    }
}

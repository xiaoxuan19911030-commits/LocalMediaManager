using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[Collection(RuntimeDiagnosticsCollection.Name)]
public sealed class VideoSubtitleServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-subtitle-tests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void DiscoverSidecarSubtitles_MatchesStemOrdersChineseFirstAndIsolatesMultiVideoFolders()
    {
        string multiDir = Path.Combine(root, "multi");
        Directory.CreateDirectory(multiDir);
        string videoA = Path.Combine(multiDir, "ABP-001.mp4");
        string videoB = Path.Combine(multiDir, "ABP-002.mp4");
        File.WriteAllBytes(videoA, []);
        File.WriteAllBytes(videoB, []);
        File.WriteAllText(Path.Combine(multiDir, "ABP-001.en.vtt"), "WEBVTT\n");
        File.WriteAllText(Path.Combine(multiDir, "ABP-001.zh.ass"), "[Events]\n");
        File.WriteAllText(Path.Combine(multiDir, "ABP-001.chs.srt"), "1\n");
        File.WriteAllText(Path.Combine(multiDir, "ABP-001.srt"), "1\n");
        File.WriteAllText(Path.Combine(multiDir, "ABP-002.zh.srt"), "1\n");

        IReadOnlyList<DiscoveredSubtitleFile> multiTracks = VideoSubtitleService.DiscoverSidecarSubtitles(videoA);
        Assert.Equal(4, multiTracks.Count);
        Assert.DoesNotContain(multiTracks, t => t.FileName.Contains("ABP-002", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("ABP-001.chs.srt", multiTracks[0].FileName);
        Assert.Equal("ABP-001.zh.ass", multiTracks[1].FileName);
        Assert.Equal("ABP-001.en.vtt", multiTracks[2].FileName);
        Assert.Equal("ABP-001.srt", multiTracks[3].FileName);

        // Single-video folder allows fallback to differently named subtitle file in the same directory.
        string singleDir = Path.Combine(root, "single");
        Directory.CreateDirectory(singleDir);
        string soloVideo = Path.Combine(singleDir, "solo-movie.mp4");
        File.WriteAllBytes(soloVideo, []);
        File.WriteAllText(Path.Combine(singleDir, "chinese-sub.srt"), "1\n");

        IReadOnlyList<DiscoveredSubtitleFile> singleTracks = VideoSubtitleService.DiscoverSidecarSubtitles(soloVideo);
        Assert.Single(singleTracks);
        Assert.Equal("chinese-sub.srt", singleTracks[0].FileName);
    }

    [Fact]
    public void ConvertToWebVtt_ConvertsSrtAssAndAppliesCompatOffsetShift()
    {
        const string srtSample = """
            1
            00:00:05,000 --> 00:00:10,000
            Early cue

            2
            00:00:12,000 --> 00:00:25,500
            Crossing cue

            3
            00:01:05,250 --> 00:01:08,750
            Later cue
            """;

        string plainVtt = VideoSubtitleService.ConvertToWebVtt(srtSample, ".srt", offsetSeconds: 0);
        Assert.StartsWith("WEBVTT", plainVtt);
        Assert.Contains("00:00:05.000 --> 00:00:10.000", plainVtt);
        Assert.Contains("00:01:05.250 --> 00:01:08.750", plainVtt);

        string shiftedVtt = VideoSubtitleService.ConvertToWebVtt(srtSample, ".srt", offsetSeconds: 15);
        Assert.DoesNotContain("Early cue", shiftedVtt);
        Assert.Contains("00:00:00.000 --> 00:00:10.500", shiftedVtt);
        Assert.Contains("Crossing cue", shiftedVtt);
        Assert.Contains("00:00:50.250 --> 00:00:53.750", shiftedVtt);

        const string assSample = """
            [Script Info]
            Title: Test

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:10.00,0:00:15.50,Default,,0,0,0,,{\pos(100,200)}第一行\N第二行
            Dialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,Dropped cue
            """;

        string assVtt = VideoSubtitleService.ConvertToWebVtt(assSample, ".ass", offsetSeconds: 5);
        Assert.StartsWith("WEBVTT", assVtt);
        Assert.DoesNotContain("Dropped cue", assVtt);
        Assert.DoesNotContain(@"\pos", assVtt);
        Assert.Contains("00:00:05.000 --> 00:00:10.500", assVtt);
        Assert.Contains("第一行\n第二行", assVtt);

        const string vttSample = """
            WEBVTT

            00:00:20.000 --> 00:00:25.000
            Original VTT line
            """;
        string shiftedVttSource = VideoSubtitleService.ConvertToWebVtt(vttSample, ".vtt", offsetSeconds: 5);
        Assert.Contains("00:00:15.000 --> 00:00:20.000", shiftedVttSource);
        Assert.Contains("Original VTT line", shiftedVttSource);
    }

    [Fact]
    public void ResourceAccessTicketService_ScopesSubtitleTicket()
    {
        var tickets = new ResourceAccessTicketService();
        var ticket = tickets.Issue(77, "subtitle", resourceType: "subtitle");

        Assert.True(tickets.Validate(ticket.Token, 77, "subtitle", "subtitle"));
        Assert.False(tickets.Validate(ticket.Token, 77, "stream"));
        Assert.False(tickets.Validate(ticket.Token, 77, "image", "subtitle"));
    }

    [Fact]
    public void DiscoverSidecarSubtitles_MatchesMovieCodeWithBoundariesInMultiVideoFolders()
    {
        string flatDir = Path.Combine(root, "flat");
        Directory.CreateDirectory(flatDir);
        string videoMain = Path.Combine(flatDir, "某演员 SSIS-001 4K.mp4");
        string videoOther = Path.Combine(flatDir, "SSIS-002.mp4");
        File.WriteAllBytes(videoMain, []);
        File.WriteAllBytes(videoOther, []);

        File.WriteAllText(Path.Combine(flatDir, "SSIS-001.chs.srt"), "1\n");
        File.WriteAllText(Path.Combine(flatDir, "ssis001.ass"), "[Events]\n");
        File.WriteAllText(Path.Combine(flatDir, "[中字] SSIS-001 简体.vtt"), "WEBVTT\n");
        File.WriteAllText(Path.Combine(flatDir, "SSIS_001.ja.srt"), "1\n");
        // Must NOT match wrong numbers / boundaries
        File.WriteAllText(Path.Combine(flatDir, "SSIS-0010.srt"), "1\n");
        File.WriteAllText(Path.Combine(flatDir, "ASSIS-001.srt"), "1\n");
        File.WriteAllText(Path.Combine(flatDir, "SSIS-002.chs.srt"), "1\n");

        IReadOnlyList<DiscoveredSubtitleFile> matched = VideoSubtitleService.DiscoverSidecarSubtitles(videoMain, "SSIS-001");
        string[] names = matched.Select(m => m.FileName).ToArray();
        Assert.Contains("SSIS-001.chs.srt", names);
        Assert.Contains("ssis001.ass", names);
        Assert.Contains("[中字] SSIS-001 简体.vtt", names);
        Assert.Contains("SSIS_001.ja.srt", names);
        Assert.DoesNotContain("SSIS-0010.srt", names);
        Assert.DoesNotContain("ASSIS-001.srt", names);
        Assert.DoesNotContain("SSIS-002.chs.srt", names);
    }

    [Fact]
    public async Task ManagedSubtitles_UploadListReadAndDeleteWorkAgainstMediaStorageWithoutTouchingVideoFolder()
    {
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string dbPath = Path.Combine(root, "data", "LocalMediaManager.db");
        string videoDir = Path.Combine(root, "Movies");
        string imageRoot = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(videoDir);
        Directory.CreateDirectory(imageRoot);

        string videoPath = Path.Combine(videoDir, "Test Clip SSIS-108.mp4");
        await File.WriteAllBytesAsync(videoPath, new byte[64]);
        string[] initialVideoFiles = Directory.GetFiles(videoDir);

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE AppSettings SET ValueJson=$imgRoot WHERE Key='mediaStorage.rootPath';
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt) VALUES(1, 'Main', 'Standard', $now, $now);
                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(501, 'SSIS-108', 'Managed Subtitle Test', 120, 1, 'Complete', $now, $now, $now);
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(601, 501, 1, $vpath, $vnorm, 'Test Clip SSIS-108.mp4', '.mp4', 64, 'Video', 'Local', 1, 'Present', 120, $now, $now, $now);
                """;
            cmd.Parameters.AddWithValue("$imgRoot", JsonSerializer.Serialize(imageRoot));
            cmd.Parameters.AddWithValue("$vpath", videoPath);
            cmd.Parameters.AddWithValue("$vnorm", videoPath.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var mediaStorage = new MediaStoragePathResolver(dbPath, root, imageRoot);
        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var tickets = new ResourceAccessTicketService();
        var service = new VideoSubtitleService(dbPath, locator, ffmpegSettings, tickets, mediaStorage);

        const string sampleSrt = "1\n00:00:02,000 --> 00:00:05,000\n你好世界\n";
        await using (var s1 = new MemoryStream(Encoding.UTF8.GetBytes(sampleSrt)))
        {
            VideoSubtitleListDto afterFirst = await service.UploadManagedSubtitleAsync(501, 601, "custom.chs.srt", s1, s1.Length, CancellationToken.None);
            VideoSubtitleTrackDto track = Assert.Single(afterFirst.Items);
            Assert.Equal("managed", track.Source);
            Assert.True(track.Deletable);
            Assert.Equal("custom.chs.srt", track.FileName);
            // Emby layout: managed subtitles live directly in the movie resource root, no "subtitles" subdir.
            Assert.True(File.Exists(Path.Combine(imageRoot, "SSIS-108", "custom.chs.srt")));
            Assert.False(Directory.Exists(Path.Combine(imageRoot, "SSIS-108", "subtitles")));
        }

        // Duplicate filename auto-renames cleanly without overwriting
        await using (var s2 = new MemoryStream(Encoding.UTF8.GetBytes(sampleSrt)))
        {
            VideoSubtitleListDto afterSecond = await service.UploadManagedSubtitleAsync(501, 601, "custom.chs.srt", s2, s2.Length, CancellationToken.None);
            Assert.Equal(2, afterSecond.Items.Count);
            Assert.Contains(afterSecond.Items, t => t.FileName == "custom.chs-2.srt");
        }

        // ReadWebVttContentAsync converts managed SRT cleanly
        string? vtt = await service.ReadWebVttContentAsync(501, 601, 0, 0, CancellationToken.None);
        Assert.NotNull(vtt);
        Assert.Contains("你好世界", vtt);

        // Movie folder untouched throughout
        Assert.Equal(initialVideoFiles, Directory.GetFiles(videoDir));

        // Security checks
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UploadManagedSubtitleAsync(501, 601, "bad.exe", new MemoryStream([1, 2, 3]), 3, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DeleteManagedSubtitleAsync(501, 601, "../escape.srt", CancellationToken.None));

        VideoSubtitleListDto afterDelete = await service.DeleteManagedSubtitleAsync(501, 601, "custom.chs-2.srt", CancellationToken.None);
        Assert.Single(afterDelete.Items);
        Assert.False(File.Exists(Path.Combine(imageRoot, "SSIS-108", "custom.chs-2.srt")));

        // Legacy managed subtitles left in <root>/<编号>/subtitles/ stay readable after the Emby rename.
        string legacyDir = Path.Combine(imageRoot, "SSIS-108", "subtitles");
        Directory.CreateDirectory(legacyDir);
        string legacySub = Path.Combine(legacyDir, "legacy.chs.srt");
        await File.WriteAllTextAsync(legacySub, "1\n00:00:03,000 --> 00:00:04,000\n旧字幕\n");
        VideoSubtitleListDto withLegacy = await service.ListAsync(501, 601, CancellationToken.None);
        Assert.Contains(withLegacy.Items, t => t.FileName == "legacy.chs.srt" && t.Source == "managed");
    }

    [Fact]
    public async Task AutoManageSubtitles_RespectsDefaultOffCopyDeduplicationMultiPartOrderingAndMoveSafety()
    {
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string dbPath = Path.Combine(root, "data", "LocalMediaManager.db");
        string videoDir = Path.Combine(root, "Library");
        string sharedDir = Path.Combine(root, "Shared");
        string imageRoot = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(videoDir);
        Directory.CreateDirectory(sharedDir);
        Directory.CreateDirectory(imageRoot);

        string cd1Path = Path.Combine(videoDir, "SSIS-200-CD1.mp4");
        string cd2Path = Path.Combine(videoDir, "SSIS-200-CD2.mp4");
        string abpPath = Path.Combine(videoDir, "ABP-300.mp4");
        string sharedA = Path.Combine(sharedDir, "ABC-101.mp4");
        string sharedB = Path.Combine(sharedDir, "DEF-202.mp4");
        await File.WriteAllBytesAsync(cd1Path, new byte[64]);
        await File.WriteAllBytesAsync(cd2Path, new byte[64]);
        await File.WriteAllBytesAsync(abpPath, new byte[64]);
        await File.WriteAllBytesAsync(sharedA, new byte[64]);
        await File.WriteAllBytesAsync(sharedB, new byte[64]);

        string cd1Sub = Path.Combine(videoDir, "SSIS-200-CD1.chs.srt");
        string cd2Sub = Path.Combine(videoDir, "SSIS-200-CD2.chs.srt");
        string abpSub = Path.Combine(videoDir, "[Team]ABP-300.ass");
        string sharedSub = Path.Combine(sharedDir, "ABC-101_DEF-202.srt");
        await File.WriteAllTextAsync(cd1Sub, "1\n00:00:01,000 --> 00:00:02,000\nCD1\n");
        await File.WriteAllTextAsync(cd2Sub, "1\n00:00:01,000 --> 00:00:02,000\nCD2\n");
        await File.WriteAllTextAsync(abpSub, "[Script Info]\n[Events]\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,ABP\n");
        await File.WriteAllTextAsync(sharedSub, "1\n00:00:01,000 --> 00:00:02,000\nShared\n");

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE AppSettings SET ValueJson=$imgRoot WHERE Key='mediaStorage.rootPath';
                INSERT INTO Libraries(Id, Name, LibraryType, IsEnabled, CreatedAt, UpdatedAt) VALUES(1, 'Main', 'Standard', 1, $now, $now);
                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(701, 'SSIS-200', 'MultiPart', 120, 1, 'Complete', $now, $now, $now),
                      (702, 'ABP-300', 'CodeSub', 120, 1, 'Complete', $now, $now, $now),
                      (703, 'ABC-101', 'SharedA', 120, 1, 'Complete', $now, $now, $now),
                      (704, 'DEF-202', 'SharedB', 120, 1, 'Complete', $now, $now, $now);
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, PartIndex, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(801, 701, 1, $cd1, $cd1Norm, 'SSIS-200-CD1.mp4', '.mp4', 64, 'Video', 'Local', 1, 1, 'Present', 120, $now, $now, $now),
                      (802, 701, 1, $cd2, $cd2Norm, 'SSIS-200-CD2.mp4', '.mp4', 64, 'Video', 'Local', 0, 2, 'Present', 120, $now, $now, $now),
                      (803, 702, 1, $abp, $abpNorm, 'ABP-300.mp4', '.mp4', 64, 'Video', 'Local', 1, NULL, 'Present', 120, $now, $now, $now),
                      (804, 703, 1, $shA, $shANorm, 'ABC-101.mp4', '.mp4', 64, 'Video', 'Local', 1, NULL, 'Present', 120, $now, $now, $now),
                      (805, 704, 1, $shB, $shBNorm, 'DEF-202.mp4', '.mp4', 64, 'Video', 'Local', 1, NULL, 'Present', 120, $now, $now, $now);
                """;
            cmd.Parameters.AddWithValue("$imgRoot", JsonSerializer.Serialize(imageRoot));
            cmd.Parameters.AddWithValue("$cd1", cd1Path);
            cmd.Parameters.AddWithValue("$cd1Norm", cd1Path.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$cd2", cd2Path);
            cmd.Parameters.AddWithValue("$cd2Norm", cd2Path.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$abp", abpPath);
            cmd.Parameters.AddWithValue("$abpNorm", abpPath.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$shA", sharedA);
            cmd.Parameters.AddWithValue("$shANorm", sharedA.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$shB", sharedB);
            cmd.Parameters.AddWithValue("$shBNorm", sharedB.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var mediaStorage = new MediaStoragePathResolver(dbPath, root);
        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var tickets = new ResourceAccessTicketService();
        var subtitleService = new VideoSubtitleService(dbPath, locator, ffmpegSettings, tickets, mediaStorage);

        // 1. Default OFF: sidecar subtitles stay untouched on disk (in-place recognition only), while still tagging 字幕 and listing sidecars
        SubtitleAutoManageSummary defaultSummary = await subtitleService.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);
        Assert.Equal(0, defaultSummary.Moved);
        Assert.Equal(0, defaultSummary.Copied);
        Assert.Equal(0, defaultSummary.Failed);
        Assert.True(File.Exists(cd1Sub));
        Assert.True(File.Exists(cd2Sub));
        Assert.True(File.Exists(abpSub));
        Assert.True(File.Exists(sharedSub));
        VideoSubtitleListDto defaultAbpTracks = await subtitleService.ListAsync(702, 803, CancellationToken.None);
        Assert.Single(defaultAbpTracks.Items);
        Assert.Equal("sidecar", defaultAbpTracks.Items[0].Source);

        // 2. When explicitly enabled per library -> moves unique sidecars, preserves shared multi-movie sidecar as copy
        await using (var enableConn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await enableConn.OpenAsync();
            await using var enableTx = await enableConn.BeginTransactionAsync();
            await LibraryMoveExternalSubtitlesStore.SetEnabledAsync(enableConn, enableTx, 1, true);
            await enableTx.CommitAsync();
        }
        SqliteConnection.ClearAllPools();

        SubtitleAutoManageSummary moveSummary = await subtitleService.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);
        Assert.Equal(3, moveSummary.Moved);
        Assert.Equal(2, moveSummary.Copied);
        Assert.Equal(0, moveSummary.Failed);
        Assert.False(File.Exists(cd1Sub));
        Assert.False(File.Exists(cd2Sub));
        Assert.False(File.Exists(abpSub));
        Assert.True(File.Exists(sharedSub)); // Shared across ABC-101 and DEF-202 must stay untouched
        Assert.True(File.Exists(Path.Combine(imageRoot, "SSIS-200", "SSIS-200-CD1.chs.srt")));
        Assert.True(File.Exists(Path.Combine(imageRoot, "SSIS-200", "SSIS-200-CD2.chs.srt")));
        Assert.True(File.Exists(Path.Combine(imageRoot, "ABP-300", "[Team]ABP-300.ass")));
        Assert.False(Directory.Exists(Path.Combine(imageRoot, "SSIS-200", "subtitles")));

        // Second run skips identical managed files without creating -2 copies
        SubtitleAutoManageSummary secondRun = await subtitleService.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);
        Assert.Equal(0, secondRun.Copied);
        Assert.Equal(0, secondRun.Moved);
        Assert.DoesNotContain(Directory.GetFiles(Path.Combine(imageRoot, "ABP-300")), f => f.Contains("-2."));

        // ListAsync prioritizes matching part first
        VideoSubtitleListDto cd2List = await subtitleService.ListAsync(701, 802, CancellationToken.None);
        Assert.Equal(2, cd2List.Items.Count);
        Assert.Equal("SSIS-200-CD2.chs.srt", cd2List.Items[0].FileName);
        Assert.Equal("managed", cd2List.Items[0].Source);
        Assert.Equal("SSIS-200-CD1.chs.srt", cd2List.Items[1].FileName);

        // Managed copy still works after sidecar removal
        VideoSubtitleListDto abpTracks = await subtitleService.ListAsync(702, 803, CancellationToken.None);
        Assert.Single(abpTracks.Items);
        Assert.Equal("[Team]ABP-300.ass", abpTracks.Items[0].FileName);

        // FilenameSuffixTagService backfill still preserves 字幕 tag from managed subtitles
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var clearCmd = conn.CreateCommand();
            clearCmd.CommandText = "DELETE FROM MovieTags WHERE MovieId=702";
            await clearCmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();
        await FilenameSuffixTagService.BackfillAllMoviesAsync(dbPath);
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var q = conn.CreateCommand();
            q.CommandText = "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=702 AND t.Name='字幕'";
            Assert.Equal(1L, Convert.ToInt64(await q.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public async Task LibraryWorkflowServiceScan_AutoManagesSidecarSubtitlesForExistingAndNewlyImportedMovies()
    {
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string dbPath = Path.Combine(root, "data", "LocalMediaManager.db");
        string mediaDir = Path.Combine(root, "ScanLib");
        string imageRoot = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(mediaDir);
        Directory.CreateDirectory(imageRoot);

        string video1 = Path.Combine(mediaDir, "CAWD-500.mp4");
        string sub1 = Path.Combine(mediaDir, "CAWD-500.chs.srt");
        await File.WriteAllBytesAsync(video1, new byte[4096]);
        await File.WriteAllTextAsync(sub1, "1\n00:00:01,000 --> 00:00:03,000\n首扫字幕\n");

        var mediaStorage = new MediaStoragePathResolver(dbPath, root);
        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var tickets = new ResourceAccessTicketService();
        var coordinator = new SettingsSaveCoordinator(dbPath, root, Path.Combine(root, "legacy.db"),
            new MetadataProviderSettingsService(dbPath), new NfoService(dbPath, mediaStorage),
            new PlaybackSettingsService(dbPath, Path.Combine(root, "legacy.db")));
        UnifiedSettingsDto initialSettings = await coordinator.ReadAsync();
        await coordinator.SaveAsync(initialSettings with {
            Scan = new ScanSettingsDto(0),
            MediaStorage = initialSettings.MediaStorage with {
                RootPath = imageRoot,
                SubtitleAutoManageEnabled = false,
            },
        });

        var subtitleService = new VideoSubtitleService(dbPath, locator, ffmpegSettings, tickets, mediaStorage);
        var libraryService = new LibraryWorkflowService(dbPath, new MovieNumberExtractor(FindMovieNumberRules()), subtitleService: subtitleService);
        LibraryMutationResult lib = await libraryService.CreateLibraryAsync(new("ScanSub", null, true, [new(mediaDir)], nameof(LibraryType.Standard)));

        // First scan with default OFF leaves sidecar subtitle untouched in the movie folder (in-place recognition)
        ScanLaunchResult scan0 = await libraryService.StartScanAsync(lib.Id, new(FullScan: true, AutoSync: false));
        Assert.True(await libraryService.RunQueuedScanForTestsAsync(scan0.TaskId));
        Assert.True(File.Exists(sub1));
        Assert.False(File.Exists(Path.Combine(imageRoot, "CAWD-500", "CAWD-500.chs.srt")));

        // Enabling per-library MoveExternalSubtitlesToStorage moves matched sidecar subtitles into MediaStorage
        await libraryService.UpdateLibraryAsync(lib.Id, new("ScanSub", null, true, [new(mediaDir)], nameof(LibraryType.Standard),
            MoveExternalSubtitlesToStorage: true));
        ScanLaunchResult scan1 = await libraryService.StartScanAsync(lib.Id, new(FullScan: false, AutoSync: false));
        Assert.True(await libraryService.RunQueuedScanForTestsAsync(scan1.TaskId));
        Assert.True(File.Exists(Path.Combine(imageRoot, "CAWD-500", "CAWD-500.chs.srt")));
        Assert.False(File.Exists(sub1));

        // Loose coded subtitle placed in a subdirectory is also moved on rescan; unrecognized subtitle stays untouched
        string looseDir = Path.Combine(mediaDir, "InboxSubs");
        Directory.CreateDirectory(looseDir);
        string looseMatched = Path.Combine(looseDir, "CAWD-500.cht.srt");
        string looseUnknown = Path.Combine(looseDir, "random-note.srt");
        await File.WriteAllTextAsync(looseMatched, "1\n00:00:01,000 --> 00:00:04,000\n散落字幕\n");
        await File.WriteAllTextAsync(looseUnknown, "1\n00:00:01,000 --> 00:00:02,000\n未知字幕\n");

        ScanLaunchResult scan2 = await libraryService.StartScanAsync(lib.Id, new(FullScan: false, AutoSync: false));
        Assert.True(await libraryService.RunQueuedScanForTestsAsync(scan2.TaskId));
        Assert.True(File.Exists(Path.Combine(imageRoot, "CAWD-500", "CAWD-500.cht.srt")));
        Assert.False(File.Exists(looseMatched));
        Assert.True(File.Exists(looseUnknown));

        // Read-only (Imported) libraries must NEVER persist or execute subtitle moving
        string roDir = Path.Combine(root, "ReadOnlyLib");
        Directory.CreateDirectory(roDir);
        string roVideo = Path.Combine(roDir, "RO-100.mp4");
        string roSub = Path.Combine(roDir, "RO-100.srt");
        await File.WriteAllBytesAsync(roVideo, new byte[4096]);
        await File.WriteAllTextAsync(roSub, "1\n00:00:01,000 --> 00:00:02,000\n只读字幕\n");
        LibraryMutationResult roLib = await libraryService.CreateLibraryAsync(new("ReadOnly", null, true, [new(roDir)], nameof(LibraryType.Imported),
            MoveExternalSubtitlesToStorage: true));
        ScanLaunchResult roScan = await libraryService.StartScanAsync(roLib.Id, new(FullScan: true, AutoSync: false));
        Assert.True(await libraryService.RunQueuedScanForTestsAsync(roScan.TaskId));
        Assert.True(File.Exists(roSub));
        Assert.False(File.Exists(Path.Combine(imageRoot, "RO-100", "RO-100.srt")));
    }

    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            string file = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("movie-number-rules.json");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

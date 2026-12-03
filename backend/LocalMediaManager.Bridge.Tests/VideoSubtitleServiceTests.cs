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
            Assert.True(File.Exists(Path.Combine(imageRoot, "SSIS-108", "subtitles", "custom.chs.srt")));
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
        Assert.False(File.Exists(Path.Combine(imageRoot, "SSIS-108", "subtitles", "custom.chs-2.srt")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Mp4CttsRepairTests : IDisposable
{
    private readonly string tempDir;

    public Mp4CttsRepairTests()
    {
        tempDir = Path.Combine(Path.GetTempPath(), $"lmm-ctts-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void H264UnescapeRbsp_StripsEmulationPreventionBytes()
    {
        byte[] escaped = [0x00, 0x00, 0x03, 0x01, 0x00, 0x00, 0x03, 0x00, 0x42];
        Span<byte> unescaped = stackalloc byte[32];
        int len = H264PocParser.UnescapeRbsp(escaped, unescaped);
        Assert.Equal(new byte[] { 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x42 }, unescaped[..len].ToArray());
    }

    [Fact]
    public void AdaptivePlaybackHlsService_ValidatesAssetAllowlist()
    {
        Assert.True(AdaptivePlaybackHlsService.TryParseAssetName("index.m3u8", out string k1, out _, out _));
        Assert.Equal("playlist", k1);
        Assert.True(AdaptivePlaybackHlsService.TryParseAssetName("init.mp4", out string k2, out _, out _));
        Assert.Equal("init", k2);
        Assert.True(AdaptivePlaybackHlsService.TryParseAssetName("seg-42.m4s", out string k3, out int idx3, out string ext3));
        Assert.Equal("segment", k3);
        Assert.Equal(42, idx3);
        Assert.Equal("m4s", ext3);
        Assert.True(AdaptivePlaybackHlsService.TryParseAssetName("seg-0.ts", out string k4, out int idx4, out string ext4));
        Assert.Equal("segment", k4);
        Assert.Equal(0, idx4);
        Assert.Equal("ts", ext4);

        Assert.False(AdaptivePlaybackHlsService.TryParseAssetName("../secret.ts", out _, out _, out _));
        Assert.False(AdaptivePlaybackHlsService.TryParseAssetName("live.m3u8", out _, out _, out _));
        Assert.False(AdaptivePlaybackHlsService.TryParseAssetName("seg--1.m4s", out _, out _, out _));
        Assert.False(AdaptivePlaybackHlsService.TryParseAssetName("video.mp4", out _, out _, out _));
    }

    [Fact]
    public void AdaptivePlaybackHlsService_BuildsAlignedPlaylistAndConditionalYadifArgs()
    {
        string playlist = AdaptivePlaybackHlsService.BuildTsVodPlaylist(10.5, "?ticket=abc");
        Assert.Contains("#EXT-X-PLAYLIST-TYPE:VOD", playlist);
        Assert.Contains("seg-0.ts?ticket=abc", playlist);
        Assert.Contains("seg-1.ts?ticket=abc", playlist);
        Assert.Contains("seg-2.ts?ticket=abc", playlist);
        Assert.Contains("#EXT-X-ENDLIST", playlist);

        string rewritten = AdaptivePlaybackHlsService.RewriteRemuxPlaylist("#EXTM3U\n#EXTINF:3.6,\nseg-0.ts\n#EXT-X-ENDLIST\n", "?ticket=xyz");
        Assert.Contains("seg-0.ts?ticket=xyz", rewritten);

        string[] progArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments("/media/demo.mkv", 3, isRemux: false, deinterlace: false, copyAudio: true, useMp4ToAnnexB: false, threadCount: 4);
        Assert.DoesNotContain(progArgs, a => a.Contains("yadif", StringComparison.Ordinal));
        Assert.Contains("6", progArgs); // 3 * 2.0s start offset
        Assert.Contains("-avoid_negative_ts", progArgs);
        Assert.Contains("make_zero", progArgs);
        Assert.Contains("-f", progArgs);
        Assert.Contains("segment", progArgs);
        Assert.Contains("-initial_offset", progArgs);
        Assert.DoesNotContain("-output_ts_offset", progArgs);
        Assert.Contains("ultrafast", progArgs);

        // Hybrid seek for unindexed .ts > 10s: segment 6 = 12.0s => -ss 2 before -i and -ss 10 after -i
        string[] tsHybridArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments("/media/clip.ts", 6, isRemux: false, deinterlace: false, copyAudio: true, useMp4ToAnnexB: false, threadCount: 2);
        int tsInputIdx = Array.IndexOf(tsHybridArgs, "-i");
        Assert.True(tsInputIdx > 1);
        Assert.Equal("-ss", tsHybridArgs[tsInputIdx - 2]);
        Assert.Equal("2", tsHybridArgs[tsInputIdx - 1]);
        Assert.Equal("-ss", tsHybridArgs[tsInputIdx + 2]);
        Assert.Equal("10", tsHybridArgs[tsInputIdx + 3]);

        string[] interlaceArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments("/media/old.mkv", 0, isRemux: false, deinterlace: true, copyAudio: false, useMp4ToAnnexB: false, threadCount: 4);
        Assert.Contains(interlaceArgs, a => a.Contains("yadif=0:-1:1", StringComparison.Ordinal));
        Assert.Contains("aac", interlaceArgs);

        string[] remuxArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments("/media/clip.ts", 2, isRemux: true, deinterlace: false, copyAudio: true, useMp4ToAnnexB: false, threadCount: 2);
        Assert.Contains("copy", remuxArgs);
        Assert.DoesNotContain("-ss", remuxArgs);
        Assert.Contains("vod", remuxArgs);
    }

    [Fact]
    public void AdaptivePlaybackHlsService_TranscodeSeekProducesExact2sAlignedSegments()
    {
        var locator = new FfmpegLocator(Path.Combine(tempDir, "dummy.db"), tempDir, searchEnvironmentPath: true);
        FfmpegLookupResult ffmpeg = locator.Locate();
        string? ffprobe = locator.LocateProbe();
        if (!ffmpeg.Found || ffmpeg.Path is null || ffprobe is null) {
            return;
        }

        string sampleMp4 = Path.Combine(tempDir, "seek_sample.mp4");
        string sampleTs = Path.Combine(tempDir, "seek_sample.ts");

        RunTool(ffmpeg.Path,
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "testsrc2=size=160x120:rate=30:duration=16",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=16",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k",
            sampleMp4);

        RunTool(ffmpeg.Path,
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "testsrc2=size=160x120:rate=30:duration=20",
            "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=20",
            "-output_ts_offset", "500",
            "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k",
            "-f", "mpegts",
            sampleTs);

        // 1. Indexed container (.mp4) seek to segment 4 (8.0s)
        string mp4OutDir = Path.Combine(tempDir, "out_mp4");
        Directory.CreateDirectory(mp4OutDir);
        string[] mp4Args = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            sampleMp4, startSegment: 4, isRemux: false, deinterlace: false, copyAudio: true, useMp4ToAnnexB: false, threadCount: 2);
        RunToolInDir(ffmpeg.Path, mp4OutDir, mp4Args);

        string mp4Playlist = File.ReadAllText(Path.Combine(mp4OutDir, "live.m3u8"));
        Assert.Contains("seg-4.ts", mp4Playlist);
        Assert.Contains("seg-5.ts", mp4Playlist);
        AssertSegmentTiming(ffprobe, Path.Combine(mp4OutDir, "seg-4.ts"), expectedStartMin: 9.0, expectedStartMax: 9.8);
        AssertSegmentTiming(ffprobe, Path.Combine(mp4OutDir, "seg-5.ts"), expectedStartMin: 11.0, expectedStartMax: 11.8);

        // 2. Unindexed non-zero-start transport stream (.ts) hybrid seek to segment 6 (12.0s)
        string tsOutDir = Path.Combine(tempDir, "out_ts");
        Directory.CreateDirectory(tsOutDir);
        string[] tsArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            sampleTs, startSegment: 6, isRemux: false, deinterlace: false, copyAudio: true, useMp4ToAnnexB: false, threadCount: 2);
        RunToolInDir(ffmpeg.Path, tsOutDir, tsArgs);

        string tsPlaylist = File.ReadAllText(Path.Combine(tsOutDir, "live.m3u8"));
        Assert.Contains("seg-6.ts", tsPlaylist);
        Assert.Contains("seg-7.ts", tsPlaylist);
        AssertSegmentTiming(ffprobe, Path.Combine(tsOutDir, "seg-6.ts"), expectedStartMin: 13.0, expectedStartMax: 13.8);
        AssertSegmentTiming(ffprobe, Path.Combine(tsOutDir, "seg-7.ts"), expectedStartMin: 15.0, expectedStartMax: 15.8);
    }

    private static void AssertSegmentTiming(string ffprobe, string segmentPath, double expectedStartMin, double expectedStartMax)
    {
        string json = RunTool(ffprobe,
            "-v", "error",
            "-show_entries", "format=start_time,duration",
            "-of", "json",
            segmentPath);
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement fmt = doc.RootElement.GetProperty("format");
        double startTime = double.Parse(fmt.GetProperty("start_time").GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture);
        double duration = double.Parse(fmt.GetProperty("duration").GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture);
        Assert.InRange(startTime, expectedStartMin, expectedStartMax);
        Assert.InRange(duration, 1.7, 2.3);
    }

    [Fact]
    public void Mp4CttsRepairService_DetectsBrokenCtts_PreservesHealthyMp4_AndProducesMonotonicFrames()
    {
        var locator = new FfmpegLocator(Path.Combine(tempDir, "dummy.db"), tempDir, searchEnvironmentPath: true);
        FfmpegLookupResult ffmpeg = locator.Locate();
        string? ffprobe = locator.LocateProbe();
        if (!ffmpeg.Found || ffmpeg.Path is null || ffprobe is null) {
            return;
        }

        string healthyBFrames = Path.Combine(tempDir, "healthy_b.mp4");
        string brokenCtts = Path.Combine(tempDir, "broken_ctts.mp4");
        string zeroBFrames = Path.Combine(tempDir, "no_b.mp4");

        // 1. Healthy progressive H.264 with B-frames (bf=2) + AAC audio
        RunTool(ffmpeg.Path,
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "testsrc2=size=160x120:rate=30:duration=5",
            "-f", "lavfi", "-i", "sine=frequency=1000:sample_rate=48000:duration=5",
            "-c:v", "libx264", "-profile:v", "high", "-bf", "2", "-g", "30", "-pix_fmt", "yuv420p",
            "-c:a", "aac", "-b:a", "128k",
            healthyBFrames);

        // 2. Broken MP4 with pts==dts (missing ctts) identical to problematic releases
        RunTool(ffmpeg.Path,
            "-y", "-v", "error",
            "-i", healthyBFrames,
            "-c", "copy", "-bsf:v", "setts=pts=DTS",
            brokenCtts);

        // 3. Progressive H.264 with bf=0 (Baseline/High without B-frames)
        RunTool(ffmpeg.Path,
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "testsrc2=size=160x120:rate=30:duration=2",
            "-c:v", "libx264", "-bf", "0", "-pix_fmt", "yuv420p",
            zeroBFrames);

        var repair = new Mp4CttsRepairService();

        Mp4InspectionResult healthyInspect = repair.Inspect(healthyBFrames);
        Assert.True(healthyInspect.IsSupportedMp4);
        Assert.False(healthyInspect.NeedsCttsRepair);
        Assert.False(healthyInspect.IsInterlacedSps);

        Mp4InspectionResult noBInspect = repair.Inspect(zeroBFrames);
        Assert.True(noBInspect.IsSupportedMp4);
        Assert.False(noBInspect.NeedsCttsRepair);

        Mp4InspectionResult brokenInspect = repair.Inspect(brokenCtts);
        Assert.True(brokenInspect.IsSupportedMp4);
        Assert.True(brokenInspect.NeedsCttsRepair);
        Assert.False(brokenInspect.IsInterlacedSps);

        // Build full fMP4 stream (init.mp4 + all segments) and verify strictly monotonic decoded PTS
        Mp4HlsTrackIndex? index = repair.GetOrBuildIndex(brokenCtts);
        Assert.NotNull(index);
        Assert.NotEmpty(index!.Segments);

        string playlist = repair.BuildPlaylist(index, "?ticket=t1");
        Assert.Contains("#EXT-X-MAP:URI=\"init.mp4?ticket=t1\"", playlist);
        Assert.Contains("seg-0.m4s?ticket=t1", playlist);

        byte[] initBytes = repair.BuildInitSegment(index);
        string combinedFmp4 = Path.Combine(tempDir, "repaired.mp4");
        using (var outFs = File.Create(combinedFmp4)) {
            outFs.Write(initBytes);
            foreach (Mp4HlsSegment seg in index.Segments) {
                byte[] segBytes = repair.BuildMediaSegment(index, seg.Index, CancellationToken.None);
                outFs.Write(segBytes);
            }
        }

        string framesJson = RunTool(ffprobe,
            "-v", "error",
            "-select_streams", "v:0",
            "-show_entries", "frame=pts_time,pkt_dts_time,pict_type",
            "-of", "json",
            combinedFmp4);

        using JsonDocument doc = JsonDocument.Parse(framesJson);
        JsonElement frames = doc.RootElement.GetProperty("frames");
        Assert.True(frames.GetArrayLength() >= 140, $"Expected >=140 frames, got {frames.GetArrayLength()}");

        double prevPts = double.NegativeInfinity;
        int backwards = 0;
        foreach (JsonElement frame in frames.EnumerateArray()) {
            double pts = double.Parse(frame.GetProperty("pts_time").GetString()!, NumberStyles.Float, CultureInfo.InvariantCulture);
            if (pts <= prevPts) backwards++;
            prevPts = pts;
        }
        Assert.Equal(0, backwards);
    }

    private static string RunTool(string executable, params string[] args) =>
        RunToolInDir(executable, null, args);

    private static string RunToolInDir(string executable, string? workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo {
            FileName = executable,
            WorkingDirectory = workingDirectory ?? string.Empty,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string a in args) psi.ArgumentList.Add(a);
        using Process p = Process.Start(psi) ?? throw new InvalidOperationException($"Failed to start {executable}");
        string stdout = p.StandardOutput.ReadToEnd();
        string stderr = p.StandardError.ReadToEnd();
        p.WaitForExit(30_000);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"{Path.GetFileName(executable)} exited with {p.ExitCode}: {stderr}");
        return stdout;
    }
}

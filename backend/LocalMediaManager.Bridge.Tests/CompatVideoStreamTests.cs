using System;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CompatVideoStreamTests
{
    [Fact]
    public void BuildFfmpegArguments_IncludesDeinterlacePtsRebuildAndFragMp4Flags()
    {
        string[] args = CompatVideoStreamService.BuildFfmpegArguments(@"C:\media\EKDV-693.mp4", 0, 4);

        Assert.Contains("+genpts+discardcorrupt", args);
        Assert.Contains("yadif=0:-1:1,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p", args);
        Assert.Contains("-fps_mode", args);
        Assert.Contains("vfr", args);
        Assert.Contains("-enc_time_base", args);
        Assert.Contains("1/90000", args);
        Assert.Contains("-video_track_timescale", args);
        Assert.Contains("90000", args);
        Assert.Contains("libx264", args);
        Assert.Contains("veryfast", args);
        Assert.Contains("-tune", args);
        Assert.Contains("zerolatency", args);
        Assert.Contains("-bf", args);
        Assert.Contains("0", args);
        Assert.Contains("-g", args);
        Assert.Contains("15", args);
        Assert.Contains("frag_keyframe+empty_moov+default_base_moof", args);
        Assert.Contains("-f", args);
        Assert.Contains("mp4", args);
        Assert.Equal("pipe:1", args[^1]);
        Assert.DoesNotContain("-ss", args);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.4)]
    [InlineData(-12)]
    [InlineData(double.NaN)]
    public void BuildFfmpegArguments_OmitsSeekWhenStartIsAtOrBelowHalfSecond(double startSeconds)
    {
        string[] args = CompatVideoStreamService.BuildFfmpegArguments("/media/EKDV-693.mp4", startSeconds, 4);
        Assert.DoesNotContain("-ss", args);
    }

    [Fact]
    public void BuildFfmpegArguments_IncludesFormattedSeekBeforeInputAndClampsThreads()
    {
        string[] args = CompatVideoStreamService.BuildFfmpegArguments("/media/EKDV-693.mp4", 125.5, 99);

        int ssIndex = Array.IndexOf(args, "-ss");
        int inputIndex = Array.IndexOf(args, "-i");
        Assert.True(ssIndex >= 0 && inputIndex > ssIndex);
        Assert.Equal("125.5", args[ssIndex + 1]);

        int threadsIndex = Array.IndexOf(args, "-threads");
        Assert.True(threadsIndex >= 0);
        Assert.Equal("16", args[threadsIndex + 1]);
    }

    [Fact]
    public void BuildFfmpegArguments_RejectsBlankVideoPath()
    {
        Assert.Throws<ArgumentException>(() => CompatVideoStreamService.BuildFfmpegArguments("   ", 0, 4));
    }

    [Fact]
    public void BuildFfmpegArguments_UsesVaapiPipelineWhenDeviceProvided()
    {
        string[] args = CompatVideoStreamService.BuildFfmpegArguments("/media/tokyo-hot-n0780.wmv", 12.5, 4, "/dev/dri/renderD128");

        int hwIndex = Array.IndexOf(args, "-init_hw_device");
        Assert.True(hwIndex >= 0);
        Assert.Equal("vaapi=va:/dev/dri/renderD128", args[hwIndex + 1]);
        Assert.Contains("-filter_hw_device", args);
        Assert.Contains("yadif=0:-1:1,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12,hwupload", args);
        Assert.Contains("h264_vaapi", args);
        Assert.DoesNotContain("libx264", args);
        Assert.Equal("pipe:1", args[^1]);
    }

    [Fact]
    public void AdaptivePlaybackHls_BuildHlsFfmpegArguments_SupportsVaapiAndSoftwareFallback()
    {
        string[] vaapiArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            "/media/tokyo-hot-n0780.wmv", startSegment: 0, isRemux: false, deinterlace: false,
            copyAudio: false, useMp4ToAnnexB: false, threadCount: 4, vaapiDevice: "/dev/dri/renderD128");

        int hwIndex = Array.IndexOf(vaapiArgs, "-init_hw_device");
        Assert.True(hwIndex >= 0);
        Assert.Equal("vaapi=va:/dev/dri/renderD128", vaapiArgs[hwIndex + 1]);
        Assert.Contains("-filter_hw_device", vaapiArgs);
        Assert.Contains("scale=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12,hwupload", vaapiArgs);
        Assert.Contains("h264_vaapi", vaapiArgs);
        Assert.DoesNotContain("libx264", vaapiArgs);

        string[] vaapiDeintArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            "/media/interlaced.ts", startSegment: 3, isRemux: false, deinterlace: true,
            copyAudio: true, useMp4ToAnnexB: false, threadCount: 4, vaapiDevice: "/dev/dri/renderD128");
        Assert.Contains("yadif=0:-1:1,scale=trunc(iw/2)*2:trunc(ih/2)*2,format=nv12,hwupload", vaapiDeintArgs);

        string[] cpuArgs = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            "/media/tokyo-hot-n0780.wmv", startSegment: 0, isRemux: false, deinterlace: false,
            copyAudio: false, useMp4ToAnnexB: false, threadCount: 12, vaapiDevice: null);
        Assert.DoesNotContain("-init_hw_device", cpuArgs);
        Assert.DoesNotContain("zerolatency", cpuArgs);
        Assert.Contains("libx264", cpuArgs);
        Assert.Contains("-bf", cpuArgs);
        Assert.Contains("-maxrate", cpuArgs);
        Assert.Contains("4500k", cpuArgs);
        Assert.Contains("scale=trunc(iw/2)*2:trunc(ih/2)*2,format=yuv420p", cpuArgs);

        string[] cpu720Args = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            "/media/tokyo-hot-n0780.wmv", startSegment: 0, isRemux: false, deinterlace: false,
            copyAudio: false, useMp4ToAnnexB: false, threadCount: 12, vaapiDevice: null, capSoftwareTo720p: true);
        Assert.Contains("2800k", cpu720Args);
        Assert.Contains(cpu720Args, a => a.Contains("720/ih", StringComparison.Ordinal) && a.Contains("fast_bilinear", StringComparison.Ordinal));

        string[] compat720Args = CompatVideoStreamService.BuildFfmpegArguments(
            "/media/tokyo-hot-n0780.wmv", 0, 12, vaapiDevice: null, capSoftwareTo720p: true);
        Assert.Contains("2800k", compat720Args);
        Assert.Contains(compat720Args, a => a.Contains("720/ih", StringComparison.Ordinal) && a.Contains("fast_bilinear", StringComparison.Ordinal));
    }

    [Fact]
    public void HardwareTranscodeService_NormalizesModeAndBuildsValid128x128ProbeArgs()
    {
        Assert.Equal("auto", HardwareTranscodeService.NormalizeMode(null));
        Assert.Equal("auto", HardwareTranscodeService.NormalizeMode("AUTO"));
        Assert.Equal("auto", HardwareTranscodeService.NormalizeMode("unknown"));
        Assert.Equal("off", HardwareTranscodeService.NormalizeMode("off"));
        Assert.Equal("off", HardwareTranscodeService.NormalizeMode(" OFF "));
        Assert.Equal("original", HardwareTranscodeService.NormalizeSoftwareResolution(null));
        Assert.Equal("original", HardwareTranscodeService.NormalizeSoftwareResolution("1080p"));
        Assert.Equal("720p", HardwareTranscodeService.NormalizeSoftwareResolution("720p"));
        Assert.Equal("720p", HardwareTranscodeService.NormalizeSoftwareResolution(" 720P "));

        string[] probeArgs = HardwareTranscodeService.BuildVaapiProbeArguments("/dev/dri/renderD128");
        int hwIndex = Array.IndexOf(probeArgs, "-init_hw_device");
        Assert.True(hwIndex >= 0);
        Assert.Equal("vaapi=va:/dev/dri/renderD128", probeArgs[hwIndex + 1]);
        Assert.Contains("-filter_hw_device", probeArgs);
        Assert.Contains("color=c=black:s=128x128:d=0.1", probeArgs);
        Assert.Contains("format=nv12,hwupload", probeArgs);
        Assert.Contains("h264_vaapi", probeArgs);
        Assert.Equal("-", probeArgs[^1]);
    }

    [Fact]
    public async System.Threading.Tasks.Task PlaybackSettingsService_PersistsHardwareTranscodeModeAndPreferencesDoNotResetIt()
    {
        string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "lmm-hw-test-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(tempDir);
        try {
            string dbPath = System.IO.Path.Combine(tempDir, "LocalMediaManager.db");
            string configPath = System.IO.Path.Combine(tempDir, "config.db");
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE AppSettings (Key TEXT PRIMARY KEY, ValueJson TEXT NOT NULL, ValueType TEXT NOT NULL, UpdatedAt TEXT NOT NULL);";
                await cmd.ExecuteNonQueryAsync();
            }

            var service = new PlaybackSettingsService(dbPath, configPath);
            PlaybackSettingsDto initial = await service.ReadAsync();
            Assert.Equal("auto", initial.HardwareTranscodeMode);
            Assert.Equal("original", initial.SoftwareTranscodeResolution);

            PlaybackSettingsDto savedOff = await service.SaveAsync(initial with { HardwareTranscodeMode = "off", SoftwareTranscodeResolution = "720p" });
            Assert.Equal("off", savedOff.HardwareTranscodeMode);
            Assert.Equal("720p", savedOff.SoftwareTranscodeResolution);
            PlaybackSettingsDto reloaded = await service.ReadAsync();
            Assert.Equal("off", reloaded.HardwareTranscodeMode);
            Assert.Equal("720p", reloaded.SoftwareTranscodeResolution);

            // Runtime player preference updates (e.g. volume/rate) must not overwrite hardwareTranscodeMode or softwareTranscodeResolution.
            PlaybackSettingsDto afterPref = await service.SavePreferencesAsync(new PlaybackSettingsDto("", true, Volume: 0.45, PlaybackRate: 1.25));
            Assert.Equal("off", afterPref.HardwareTranscodeMode);
            Assert.Equal("720p", afterPref.SoftwareTranscodeResolution);
            Assert.Equal(0.45, afterPref.Volume, 3);
            PlaybackSettingsDto reloadedAfterPref = await service.ReadAsync();
            Assert.Equal("off", reloadedAfterPref.HardwareTranscodeMode);
            Assert.Equal("720p", reloadedAfterPref.SoftwareTranscodeResolution);
        } finally {
            try { System.IO.Directory.Delete(tempDir, true); } catch { }
        }
    }
}

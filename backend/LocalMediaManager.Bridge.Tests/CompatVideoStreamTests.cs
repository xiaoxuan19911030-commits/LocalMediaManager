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
}

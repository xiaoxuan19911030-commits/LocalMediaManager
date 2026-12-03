using System;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class SeekPreviewServiceTests
{
    [Theory]
    [InlineData(20)]
    [InlineData(3600)]
    [InlineData(10800)]
    public void ComputeGrid_BoundsCountsAndGeometryForShortStandardAndLongVideos(double durationSeconds)
    {
        (int interval, int cols, int rows, int count) = SeekPreviewService.ComputeGrid(durationSeconds);

        Assert.True(interval >= 1);
        Assert.InRange(count, 1, 64);
        Assert.InRange(cols, 1, 8);
        Assert.True(rows >= 1);
        Assert.True(cols * rows >= count);
    }

    [Fact]
    public void BuildSpriteFfmpegArgs_IncludesSkipFrameWebpScaleAndTileFilters()
    {
        string[] argsKeyframes = SeekPreviewService.BuildSpriteFfmpegArgs(
            @"C:\media\demo.mp4",
            @"C:\cache\sprite.webp",
            intervalSeconds: 12,
            cols: 8,
            rows: 4,
            tileWidth: 160,
            tileHeight: 90,
            keyframesOnly: true);

        Assert.Contains("-skip_frame", argsKeyframes);
        Assert.Contains("nokey", argsKeyframes);
        Assert.Contains("libwebp", argsKeyframes);
        Assert.Contains(@"C:\cache\sprite.webp", argsKeyframes);

        int vfIndex = Array.IndexOf(argsKeyframes, "-vf");
        Assert.True(vfIndex >= 0 && vfIndex + 1 < argsKeyframes.Length);
        string vf = argsKeyframes[vfIndex + 1];
        Assert.Contains("fps=1/12", vf);
        Assert.Contains("scale=160:90:force_original_aspect_ratio=decrease", vf);
        Assert.Contains("pad=160:90:(ow-iw)/2:(oh-ih)/2:black", vf);
        Assert.Contains("tile=8x4", vf);

        string[] argsDense = SeekPreviewService.BuildSpriteFfmpegArgs(
            "/media/demo.mp4",
            "/cache/sprite.webp",
            intervalSeconds: 5,
            cols: 4,
            rows: 1,
            keyframesOnly: false);

        Assert.DoesNotContain("-skip_frame", argsDense);
    }

    [Fact]
    public void BuildSpriteFfmpegArgs_ThrowsWhenInputOrOutputBlank()
    {
        Assert.Throws<ArgumentException>(() => SeekPreviewService.BuildSpriteFfmpegArgs("", "out.webp", 5, 2, 1));
        Assert.Throws<ArgumentException>(() => SeekPreviewService.BuildSpriteFfmpegArgs("in.mp4", "  ", 5, 2, 1));
    }

    [Fact]
    public void ResourceAccessTicketService_ScopesSeekPreviewTicket()
    {
        var tickets = new ResourceAccessTicketService();
        var ticket = tickets.Issue(42, "image", resourceType: "seek-preview");

        Assert.True(tickets.Validate(ticket.Token, 42, "image", "seek-preview"));
        Assert.False(tickets.Validate(ticket.Token, 42, "image", "movie"));
        Assert.False(tickets.Validate(ticket.Token, 42, "stream"));
    }
}

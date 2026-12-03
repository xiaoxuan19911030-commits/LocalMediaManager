using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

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

    public void Dispose()
    {
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

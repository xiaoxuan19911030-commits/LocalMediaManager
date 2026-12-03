using System;
using System.IO;
using System.Text;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class SeekPreviewServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-seek-preview-tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(20)]
    [InlineData(3600)]
    [InlineData(10800)]
    public void ComputeGrid_BoundsCountsAndGeometryForShortStandardAndLongVideos(double durationSeconds)
    {
        (int interval, int cols, int rows, int count) = SeekPreviewService.ComputeGrid(durationSeconds);

        Assert.True(interval >= 1);
        Assert.InRange(count, 1, 36);
        Assert.InRange(cols, 1, 6);
        Assert.True(rows >= 1);
        Assert.True(cols * rows >= count);
    }

    [Fact]
    public void BuildSingleFrameSeekArgs_PlacesFastInputSeekBeforeInputAndTargetsPipeMjpeg()
    {
        string[] args = SeekPreviewService.BuildSingleFrameSeekArgs(@"C:\media\demo.mp4", 123.45, 160, 90);

        int ssIndex = Array.IndexOf(args, "-ss");
        int inputIndex = Array.IndexOf(args, "-i");
        Assert.True(ssIndex >= 0 && inputIndex > ssIndex);
        Assert.Equal("123.45", args[ssIndex + 1]);
        Assert.Equal("1", args[Array.IndexOf(args, "-frames:v") + 1]);
        Assert.Equal("mjpeg", args[Array.IndexOf(args, "-vcodec") + 1]);
        Assert.Equal("pipe:1", args[^1]);

        string vf = args[Array.IndexOf(args, "-vf") + 1];
        Assert.Contains("scale=160:90:force_original_aspect_ratio=decrease", vf);
        Assert.Contains("pad=160:90:(ow-iw)/2:(oh-ih)/2:black", vf);

        Assert.Throws<ArgumentException>(() => SeekPreviewService.BuildSingleFrameSeekArgs("   ", 5));
    }

    [Fact]
    public void StitchFramesToWebp_BuildsValidWebpAndFillsMissingSlots()
    {
        byte[] frameRed = CreateSolidPngBytes(40, 24, SKColors.Red);
        byte[] frameBlue = CreateSolidPngBytes(40, 24, SKColors.Blue);

        byte[]? webp = SeekPreviewService.StitchFramesToWebp([frameRed, null, frameBlue, null], cols: 2, rows: 2, tileWidth: 80, tileHeight: 45);

        Assert.NotNull(webp);
        Assert.True(webp!.Length > 16);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(webp, 0, 4));
        Assert.Equal("WEBP", Encoding.ASCII.GetString(webp, 8, 4));

        Assert.Null(SeekPreviewService.StitchFramesToWebp([null, Array.Empty<byte>()], cols: 2, rows: 1));
    }

    [Fact]
    public void EnforceLruBudget_EvictsOldestSpritesAndPairedMetadataFirst()
    {
        string cacheDir = Path.Combine(root, "seek-lru");
        Directory.CreateDirectory(cacheDir);

        DateTime baseTime = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 4; i++)
        {
            string webpPath = Path.Combine(cacheDir, $"sprite-{i}.webp");
            string metaPath = Path.Combine(cacheDir, $"sprite-{i}.json");
            File.WriteAllBytes(webpPath, new byte[1024]);
            File.WriteAllText(metaPath, "{}");
            File.SetLastWriteTimeUtc(webpPath, baseTime.AddMinutes(i));
        }

        (int deleted, long freed) = SeekPreviewService.EnforceLruBudget(cacheDir, maxBytes: 2048, maxEntries: 10);

        Assert.Equal(2, deleted);
        Assert.True(freed >= 2048);
        Assert.False(File.Exists(Path.Combine(cacheDir, "sprite-0.webp")));
        Assert.False(File.Exists(Path.Combine(cacheDir, "sprite-0.json")));
        Assert.False(File.Exists(Path.Combine(cacheDir, "sprite-1.webp")));
        Assert.True(File.Exists(Path.Combine(cacheDir, "sprite-2.webp")));
        Assert.True(File.Exists(Path.Combine(cacheDir, "sprite-3.webp")));
    }

    [Fact]
    public async Task ImageAssetCacheCleanup_IncludesSeekPreviewCacheFiles()
    {
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        string dbPath = Path.Combine(root, "data", "LocalMediaManager.db");
        string imageRoot = Path.Combine(root, "MediaStorage");

        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE AppSettings SET ValueJson=$root WHERE Key='mediaStorage.rootPath'";
            cmd.Parameters.AddWithValue("$root", System.Text.Json.JsonSerializer.Serialize(imageRoot));
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        string seekDir = Path.Combine(imageRoot, ".lmm-cache", "seek-previews");
        Directory.CreateDirectory(seekDir);
        string spritePath = Path.Combine(seekDir, "movie-1-file-1.webp");
        await File.WriteAllBytesAsync(spritePath, new byte[256]);

        var service = new ImageAssetService(dbPath, imageRoot);
        ImageCachePreview preview = await service.PreviewCacheCleanupAsync();
        Assert.True(preview.Entries >= 1);
        Assert.True(preview.Bytes >= 256);

        ImageCacheCleanupResult cleaned = await service.CleanupCacheAsync(preview.ConfirmationToken);
        Assert.True(cleaned.DeletedEntries >= 1);
        Assert.False(File.Exists(spritePath));
    }

    [Fact]
    public void BuildSpriteFfmpegArgs_IncludesSkipFrameWebpScaleAndTileFilters()
    {
        string[] argsKeyframes = SeekPreviewService.BuildSpriteFfmpegArgs(
            @"C:\media\demo.mp4",
            @"C:\cache\sprite.webp",
            intervalSeconds: 12,
            cols: 6,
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
        Assert.Contains("tile=6x4", vf);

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

    private static byte[] CreateSolidPngBytes(int width, int height, SKColor color)
    {
        using var bmp = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(color);
        using var img = SKImage.FromBitmap(bmp);
        using SKData data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

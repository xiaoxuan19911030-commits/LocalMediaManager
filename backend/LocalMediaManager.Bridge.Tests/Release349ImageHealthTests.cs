using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release349ImageHealthTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r349-img-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string StorageRoot => Path.Combine(root, "MediaStorage");

    public Release349ImageHealthTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(StorageRoot);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private string WriteJpeg(string fileName, SKColor color)
    {
        string path = Path.Combine(root, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bmp = new SKBitmap(64, 64);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(color);
        using SKImage img = SKImage.FromBitmap(bmp);
        using SKData data = img.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, data.ToArray());
        return path;
    }

    private async Task<long> SeedMovieAsync(string code, string imageType, string? initialImagePath, string? sourceProvider = null, bool addBrokenPoster = false)
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        string now = "2026-12-08T08:00:00Z";
        cmd.CommandText = """
            INSERT INTO Libraries(Name, LibraryType, CreatedAt, UpdatedAt)
            SELECT 'Main', 'Standard', $at, $at
             WHERE NOT EXISTS (SELECT 1 FROM Libraries WHERE Name='Main');
            INSERT INTO Movies(Code, Title, OriginalTitle, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
            VALUES($code, $code, $code, 1, 'done', $at, $at, $at);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$at", now);
        long movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

        await using var fileCmd = conn.CreateCommand();
        fileCmd.CommandText = """
            INSERT INTO MediaFiles(MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
            SELECT $movie, Id, $path, lower($path), $name, '.mp4', 1024, 'Video', 'Standard', 1, 'Present', 120, $at, $at, $at
              FROM Libraries WHERE Name='Main' LIMIT 1;
            """;
        string videoPath = Path.Combine(root, $"{code}.mp4");
        File.WriteAllBytes(videoPath, [1, 2, 3, 4]);
        fileCmd.Parameters.AddWithValue("$movie", movieId);
        fileCmd.Parameters.AddWithValue("$path", videoPath);
        fileCmd.Parameters.AddWithValue("$name", $"{code}.mp4");
        fileCmd.Parameters.AddWithValue("$at", now);
        await fileCmd.ExecuteNonQueryAsync();

        if (!string.IsNullOrWhiteSpace(initialImagePath)) {
            await using var imgCmd = conn.CreateCommand();
            imgCmd.CommandText = """
                INSERT INTO Images(MovieId, ImageType, FilePath, Width, Height, FileSize, IsPrimary, SourceProvider, DownloadedAt, CreatedAt, UpdatedAt, Ownership, IsLocked, IsDerived, ContentType, ValidationStatus, ValidatedAt)
                VALUES($movie, $type, $path, 64, 64, 512, 1, $prov, $at, $at, $at, 'User', 0, 0, 'image/jpeg', 'Valid', $at);
                """;
            imgCmd.Parameters.AddWithValue("$movie", movieId);
            imgCmd.Parameters.AddWithValue("$type", imageType);
            imgCmd.Parameters.AddWithValue("$path", initialImagePath);
            imgCmd.Parameters.AddWithValue("$prov", sourceProvider ?? "FFmpeg");
            imgCmd.Parameters.AddWithValue("$at", now);
            await imgCmd.ExecuteNonQueryAsync();
        }

        if (addBrokenPoster) {
            await using var brokenCmd = conn.CreateCommand();
            brokenCmd.CommandText = """
                INSERT INTO Images(MovieId, ImageType, FilePath, Width, Height, FileSize, IsPrimary, SourceProvider, DownloadedAt, CreatedAt, UpdatedAt, Ownership, IsLocked, IsDerived, ContentType, ValidationStatus, ValidatedAt)
                VALUES($movie, 'Poster', $path, 64, 64, 512, 0, 'MetaTube', $at, $at, $at, 'Provider', 0, 0, 'image/jpeg', 'Valid', $at);
                """;
            brokenCmd.Parameters.AddWithValue("$movie", movieId);
            brokenCmd.Parameters.AddWithValue("$path", Path.Combine(root, "missing", $"{code}-legacy-poster.jpg"));
            brokenCmd.Parameters.AddWithValue("$at", now);
            await brokenCmd.ExecuteNonQueryAsync();
        }

        return movieId;
    }

    private async Task<long> ReadImageIdAsync(long movieId, string imageType)
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT Id FROM Images WHERE MovieId=$movie AND ImageType=$type ORDER BY Id DESC LIMIT 1";
        cmd.Parameters.AddWithValue("$movie", movieId);
        cmd.Parameters.AddWithValue("$type", imageType);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private MediaStorageSettingsDto StorageSettings() => new(
        StorageRoot,
        Path.Combine(StorageRoot, "posters"),
        Path.Combine(StorageRoot, "thumbnails"),
        Path.Combine(StorageRoot, "fanart"),
        Path.Combine(StorageRoot, "previews"),
        Path.Combine(StorageRoot, "screenshots"),
        Path.Combine(StorageRoot, "wallcrops"),
        Path.Combine(StorageRoot, "gifs"),
        Path.Combine(StorageRoot, "nfo"),
        "{Code}",
        "{Code}");

    private static long MissingCount(MetadataHealthSummary summary, string key) =>
        summary.Fields.FirstOrDefault(f => f.Key == key)?.Missing ?? -1;

    [Theory]
    [InlineData("wall", true, false, false)]
    [InlineData("detail", false, true, false)]
    [InlineData("both", true, true, true)]
    public async Task ScreenshotSetDisplayClearsMissingAndStaleBrokenPosterAlerts(
        string target, bool expectPosterFixed, bool expectFanartFixed, bool expectNoImageIssues)
    {
        string shotPath = WriteJpeg($"shot-{target}.jpg", SKColors.CornflowerBlue);
        long movieId = await SeedMovieAsync($"IMG-SHOT-{target.ToUpperInvariant()}", "Screenshot", shotPath, "FFmpeg", addBrokenPoster: target is "wall" or "both");
        long imageId = await ReadImageIdAsync(movieId, "Screenshot");

        var resolver = new MediaStoragePathResolver(Database, root);
        var workflow = new ImageWorkflowService(Database, StorageRoot, resolver);
        ImageDisplaySelectionResult res = await workflow.SetDisplayFromScreenshotAsync(movieId, imageId, new(Confirmed: true, Target: target));
        Assert.True(res.Changed);

        SmartOrganizationReader.Invalidate(Database);
        SmartOrganizationReportDto smart = await SmartOrganizationReader.ReadAsync(Database, "images", 50, forceRefresh: true);
        List<SmartOrganizationIssueDto> movieIssues = smart.Issues.Where(x => x.MovieId == movieId).ToList();

        MetadataHealthSummary health = await MetadataHealthReader.ReadAsync(Database, StorageSettings(), includeStorageInventory: false);
        MaintenanceReportDto maint = await MaintenanceReader.ReadAsync(Database, StorageRoot, "http://127.0.0.1:47831", 50, 0);

        if (expectPosterFixed) {
            Assert.DoesNotContain(movieIssues, i => i.MissingFields?.Contains("封面") == true);
            Assert.DoesNotContain(movieIssues, i => i.Title == "图片文件丢失");
            Assert.Equal(0, MissingCount(health, "poster"));
            Assert.Equal(1, health.Coverage.Poster.PhysicalMovies);
            Assert.DoesNotContain(maint.Issues, i => i.MovieId == movieId && i.Category == "封面缺失");
        }
        if (expectFanartFixed) {
            Assert.DoesNotContain(movieIssues, i => i.MissingFields?.Contains("背景图") == true);
            Assert.Equal(0, MissingCount(health, "fanart"));
            Assert.Equal(1, health.Coverage.Fanart.PhysicalMovies);
        }
        if (expectNoImageIssues) {
            Assert.Empty(movieIssues);
            Assert.Equal(0, health.Coverage.MissingCoreImageMovies);
            Assert.Equal(0, maint.Stats.MissingImages);
        }
    }

    [Fact]
    public async Task StillSetDisplaySupportsWallDetailBothAndRejectsStillTarget()
    {
        string previewPath = WriteJpeg("still-01.jpg", SKColors.MediumSeaGreen);
        long movieId = await SeedMovieAsync("IMG-STILL-01", "Preview", previewPath, "MetaTube");
        long imageId = await ReadImageIdAsync(movieId, "Preview");

        var resolver = new MediaStoragePathResolver(Database, root);
        var workflow = new ImageWorkflowService(Database, StorageRoot, resolver);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            workflow.SetDisplayFromScreenshotAsync(movieId, imageId, new(Confirmed: true, Target: "still")));

        ImageDisplaySelectionResult res = await workflow.SetDisplayFromScreenshotAsync(movieId, imageId, new(Confirmed: true, Target: "both"));
        Assert.True(res.Changed);

        SmartOrganizationReportDto smart = await SmartOrganizationReader.ReadAsync(Database, "images", 50, forceRefresh: true);
        Assert.DoesNotContain(smart.Issues, i => i.MovieId == movieId);

        MetadataHealthSummary health = await MetadataHealthReader.ReadAsync(Database, StorageSettings(), includeStorageInventory: false);
        Assert.Equal(0, MissingCount(health, "poster"));
        Assert.Equal(0, MissingCount(health, "fanart"));
        Assert.Equal(0, health.Coverage.MissingCoreImageMovies);
    }

    [Fact]
    public async Task ManualUploadReplaceForPosterFanartAndGeneratedCardClearsMissingAlerts()
    {
        long moviePosterFanart = await SeedMovieAsync("IMG-UPLOAD-01", "Screenshot", WriteJpeg("s1.jpg", SKColors.Gray));
        long movieGenCard = await SeedMovieAsync("IMG-UPLOAD-02", "Screenshot", WriteJpeg("s2.jpg", SKColors.DarkSlateGray));

        var resolver = new MediaStoragePathResolver(Database, root);
        var workflow = new ImageWorkflowService(Database, StorageRoot, resolver);

        await workflow.ReplaceAsync(moviePosterFanart, "Poster", WriteJpeg("up-poster.jpg", SKColors.Orange), allowOverwriteLocked: true);
        await workflow.ReplaceAsync(moviePosterFanart, "Fanart", WriteJpeg("up-fanart.jpg", SKColors.Purple), allowOverwriteLocked: true);

        await workflow.ReplaceAsync(movieGenCard, "GeneratedCard", WriteJpeg("up-card.jpg", SKColors.Teal), allowOverwriteLocked: true);
        await workflow.ReplaceAsync(movieGenCard, "Fanart", WriteJpeg("up-fanart2.jpg", SKColors.Gold), allowOverwriteLocked: true);

        SmartOrganizationReportDto smart = await SmartOrganizationReader.ReadAsync(Database, "images", 50, forceRefresh: true);
        Assert.DoesNotContain(smart.Issues, i => i.MovieId == moviePosterFanart || i.MovieId == movieGenCard);

        MetadataHealthSummary health = await MetadataHealthReader.ReadAsync(Database, StorageSettings(), includeStorageInventory: false);
        Assert.Equal(0, MissingCount(health, "poster"));
        Assert.Equal(0, MissingCount(health, "fanart"));
        Assert.Equal(2, health.Coverage.Poster.PhysicalMovies);
        Assert.Equal(2, health.Coverage.Fanart.PhysicalMovies);
        Assert.Equal(0, health.Coverage.MissingCoreImageMovies);

        MaintenanceReportDto maint = await MaintenanceReader.ReadAsync(Database, StorageRoot, "http://127.0.0.1:47831", 50, 0);
        Assert.Equal(0, maint.Stats.MissingImages);
    }
}

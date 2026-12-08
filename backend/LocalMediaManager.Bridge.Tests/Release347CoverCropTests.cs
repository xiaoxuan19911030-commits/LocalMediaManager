using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release347CoverCropTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r347-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public Release347CoverCropTests()
    {
        Directory.CreateDirectory(root);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    [Fact]
    public void ComputeObjectPositionX_MapsWideCoversAndDoubleSidedJacketsAccurately()
    {
        // 800x538 DVD double-sided jacket with front face on the right at CenterX = 0.7623
        var rightFace = new FaceRectangle(0.675, 0.08, 0.1746, 0.28, 0.99);
        double mapped = CoverCropService.ComputeObjectPositionX([rightFace], 800, 538, "Poster");
        Assert.InRange(mapped, 0.97, 0.985);

        // 800x538 DVD double-sided jacket with only a small thumbnail face on the left back cover
        var backThumbFace = new FaceRectangle(0.18, 0.12, 0.14, 0.22, 0.95);
        Assert.Equal(1.0, CoverCropService.ComputeObjectPositionX([backThumbFace], 800, 538, "Poster"));

        // 800x538 DVD double-sided jacket with a front-cover face close to the spine (CenterX = 0.58)
        var spineNearFace = new FaceRectangle(0.53, 0.15, 0.10, 0.20, 0.98);
        double clampedFront = CoverCropService.ComputeObjectPositionX([spineNearFace], 800, 538, "Poster");
        Assert.True(clampedFront >= 0.906, $"Expected >= 0.906 so back cover stays clipped, got {clampedFront}");

        // 1920x1080 16:9 Screenshot with left-side face must not be locked to [0.2, 0.8] or forced right
        // CenterX=0.20 with aspect=16/9 (visibleFrac=0.375, overflow=0.625) -> (0.20 - 0.1875) / 0.625 = 0.02
        var wideLeftFace = new FaceRectangle(0.15, 0.20, 0.10, 0.25, 0.98);
        Assert.Equal(0.02, CoverCropService.ComputeObjectPositionX([wideLeftFace], 1920, 1080, "Screenshot"), 4);

        var farLeftFace = new FaceRectangle(0.10, 0.20, 0.10, 0.25, 0.98);
        Assert.Equal(0.0, CoverCropService.ComputeObjectPositionX([farLeftFace], 1920, 1080, "Screenshot"), 4);

        // 400x600 portrait cover has no horizontal overflow
        Assert.Equal(0.5, CoverCropService.ComputeObjectPositionX([rightFace], 400, 600, "Poster"));
    }

    [Fact]
    public async Task ProductReaderInvalidatesStaleV1AutoFaceWhilePreservingV2AndManual()
    {
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'Main', 'Standard', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO Movies(Id, Code, Title, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES
                  (1, 'CROP-001', 'Stale V1 AutoFace', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (2, 'CROP-002', 'Current V2 AutoFace', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (3, 'CROP-003', 'Manual Right', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES
                  (1, 1, 1, 'C:\lib\CROP-001.mp4', 'c:\lib\crop-001.mp4', 'CROP-001.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (2, 2, 1, 'C:\lib\CROP-002.mp4', 'c:\lib\crop-002.mp4', 'CROP-002.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (3, 3, 1, 'C:\lib\CROP-003.mp4', 'c:\lib\crop-003.mp4', 'CROP-003.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO MovieCoverCropSettings(MovieId, CoverCropMode, CoverFocusX, CoverFocusY, CoverVersion, UpdatedAt)
                VALUES
                  (1, 'AutoFace', 0.5, 0.5, '16190:639000000000000000:2023mar', '2026-12-07T08:00:00Z'),
                  (2, 'AutoFace', 0.9754, 0.5, '16190:639000000000000000:2023mar:v2', '2026-12-07T08:00:00Z'),
                  (3, 'Right', 1.0, 0.5, NULL, '2026-12-07T08:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        MediaPageDto page = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831",
            "", null, null, null, null, null, null, null, null, 0, "all", "all",
            "all", "all", null, "code:asc", 20, 0);

        Assert.Equal(3, page.Items.Count);
        MediaCardDto staleCard = Assert.Single(page.Items, x => x.DataId == 1);
        MediaCardDto currentCard = Assert.Single(page.Items, x => x.DataId == 2);
        MediaCardDto manualCard = Assert.Single(page.Items, x => x.DataId == 3);

        Assert.Null(staleCard.CoverCrop);
        Assert.NotNull(currentCard.CoverCrop);
        Assert.Equal("AutoFace", currentCard.CoverCrop!.Mode);
        Assert.Equal(0.9754, currentCard.CoverCrop.FocusX, 4);
        Assert.NotNull(manualCard.CoverCrop);
        Assert.Equal("Right", manualCard.CoverCrop!.Mode);
        Assert.Equal(1.0, manualCard.CoverCrop.FocusX, 4);
        Assert.True(manualCard.CoverCrop.Manual);
    }

    [Fact]
    public async Task ProductReaderInlinesCoverCropAndRevisionOnDashboardAndSearch()
    {
        string recentPlayedAt = DateTimeOffset.UtcNow.AddDays(-1).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"""
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'Main', 'Standard', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO Movies(Id, Code, Title, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES
                  (1, 'CROP-001', 'Stale V1 AutoFace', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (2, 'CROP-002', 'Current V2 AutoFace', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (3, 'CROP-003', 'Manual Right', 1, 'done', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES
                  (1, 1, 1, 'C:\lib\CROP-001.mp4', 'c:\lib\crop-001.mp4', 'CROP-001.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (2, 2, 1, 'C:\lib\CROP-002.mp4', 'c:\lib\crop-002.mp4', 'CROP-002.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (3, 3, 1, 'C:\lib\CROP-003.mp4', 'c:\lib\crop-003.mp4', 'CROP-003.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO Images(Id, MovieId, ImageType, FilePath, SourceProvider, IsPrimary, CreatedAt, UpdatedAt)
                VALUES
                  (101, 1, 'Poster', 'C:\lib\crop-001.jpg', 'MetaTube', 1, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (102, 2, 'Poster', 'C:\lib\crop-002.jpg', 'MetaTube', 1, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (103, 3, 'Poster', 'C:\lib\crop-003.jpg', 'MetaTube', 1, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO UserMovieState(MovieId, PlayCount, LastPlayedAt, UpdatedAt)
                VALUES
                  (1, 1, '{recentPlayedAt}', '2026-12-07T08:00:00Z'),
                  (2, 1, '{recentPlayedAt}', '2026-12-07T08:00:00Z'),
                  (3, 1, '{recentPlayedAt}', '2026-12-07T08:00:00Z');
                INSERT INTO MovieCoverCropSettings(MovieId, CoverCropMode, CoverFocusX, CoverFocusY, CoverVersion, UpdatedAt)
                VALUES
                  (1, 'AutoFace', 0.5, 0.5, '16190:639000000000000000:2023mar', '2026-12-07T08:00:00Z'),
                  (2, 'AutoFace', 0.9754, 0.5, '16190:639000000000000000:2023mar:v2', '2026-12-07T08:00:00Z'),
                  (3, 'Right', 1.0, 0.5, NULL, '2026-12-07T08:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        DashboardDto dashboard = await ProductReader.ReadDashboardAsync(Database, "http://127.0.0.1:47831", null);
        Assert.Equal(3, dashboard.RecentImports.Count);
        Assert.Equal(3, dashboard.RecentPlays.Count);
        foreach (var list in new[] { dashboard.RecentImports, dashboard.RecentPlays }) {
            MediaCardDto stale = Assert.Single(list, x => x.DataId == 1);
            MediaCardDto current = Assert.Single(list, x => x.DataId == 2);
            MediaCardDto manual = Assert.Single(list, x => x.DataId == 3);
            Assert.Null(stale.CoverCrop);
            Assert.NotNull(current.CoverCrop);
            Assert.Equal("AutoFace", current.CoverCrop!.Mode);
            Assert.Equal(0.9754, current.CoverCrop.FocusX, 4);
            Assert.Contains("v=wall-v6-102", current.CoverUrl);
            Assert.NotNull(manual.CoverCrop);
            Assert.Equal("Right", manual.CoverCrop!.Mode);
            Assert.True(manual.CoverCrop.Manual);
            Assert.Contains("v=wall-v6-103", manual.CoverUrl);
        }

        GlobalSearchDto search = await ProductReader.SearchAsync(Database, "http://127.0.0.1:47831", "CROP-00", 10);
        Assert.Equal(3, search.Movies.Count);
        Assert.Null(Assert.Single(search.Movies, x => x.DataId == 1).CoverCrop);
        MediaCardDto searchedCurrent = Assert.Single(search.Movies, x => x.DataId == 2);
        Assert.Equal(0.9754, searchedCurrent.CoverCrop!.FocusX, 4);
        Assert.Contains("v=wall-v6-102", searchedCurrent.CoverUrl);
        Assert.True(Assert.Single(search.Movies, x => x.DataId == 3).CoverCrop!.Manual);
    }

    [Fact]
    public async Task MetadataWriteServiceClearsAutoFaceCropOnNewPosterWhileKeepingManual()
    {
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'Main', 'Standard', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO Movies(Id, Code, Title, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES
                  (10, 'SYNC-010', 'Auto Crop Movie', 0, 'pending', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (11, 'SYNC-011', 'Manual Crop Movie', 0, 'pending', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES
                  (10, 10, 1, 'C:\lib\SYNC-010.mp4', 'c:\lib\sync-010.mp4', 'SYNC-010.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (11, 11, 1, 'C:\lib\SYNC-011.mp4', 'c:\lib\sync-011.mp4', 'SYNC-011.mp4', '.mp4', 100, 'Video', 'Standard', 1, 'Present', 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO Tasks(Id, TaskType, Status, Stage, Provider, Progress, TotalItems, CompletedItems, CreatedAt, UpdatedAt)
                VALUES
                  (10, 'Sync', 'Running', 'WritingMetadata', 'MetaTube', 50, 1, 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z'),
                  (11, 'Sync', 'Running', 'WritingMetadata', 'MetaTube', 50, 1, 0, '2026-12-07T08:00:00Z', '2026-12-07T08:00:00Z');
                INSERT INTO MovieCoverCropSettings(MovieId, CoverCropMode, CoverFocusX, CoverFocusY, CoverVersion, UpdatedAt)
                VALUES
                  (10, 'AutoFace', 0.5, 0.5, 'old:v1', '2026-12-07T08:00:00Z'),
                  (11, 'Right', 1.0, 0.5, NULL, '2026-12-07T08:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var writer = new MetadataWriteService(Database);
        await writer.ApplyAsync(
            10,
            new(10, "SYNC-010", "Auto Crop Movie", null, null, 0, null, null),
            new("MetaTube", "m10", "SYNC-010", "Synced 10", null, null, null, null, null, null, null, null, [], [], []),
            new([new("Poster", Path.Combine(root, "p10.jpg"), "https://img.example/p10.jpg", 1234, Created: true, 800, 538, "image/jpeg", "h10")], null, []),
            overwrite: false,
            CancellationToken.None);

        await writer.ApplyAsync(
            11,
            new(11, "SYNC-011", "Manual Crop Movie", null, null, 0, null, null),
            new("MetaTube", "m11", "SYNC-011", "Synced 11", null, null, null, null, null, null, null, null, [], [], []),
            new([new("Poster", Path.Combine(root, "p11.jpg"), "https://img.example/p11.jpg", 1234, Created: true, 800, 538, "image/jpeg", "h11")], null, []),
            overwrite: false,
            CancellationToken.None);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd10 = conn.CreateCommand();
            cmd10.CommandText = "SELECT COUNT(*) FROM MovieCoverCropSettings WHERE MovieId=10";
            Assert.Equal(0L, Convert.ToInt64(await cmd10.ExecuteScalarAsync()));

            await using var cmd11 = conn.CreateCommand();
            cmd11.CommandText = "SELECT CoverCropMode FROM MovieCoverCropSettings WHERE MovieId=11";
            Assert.Equal("Right", Convert.ToString(await cmd11.ExecuteScalarAsync()));
        }
    }
}

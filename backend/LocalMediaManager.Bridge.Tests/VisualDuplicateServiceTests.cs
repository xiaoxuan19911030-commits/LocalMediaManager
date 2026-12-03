using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class VisualDuplicateServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-visual-dup-tests", Guid.NewGuid().ToString("N"));
    [Fact]
    public void ComputeDHash64_RejectsInvalidAndFlatFramesAndHashesGradient()
    {
        Assert.True(VisualDuplicateService.ComputeDHash64(new byte[10]).IsFlat);

        byte[] flatFrame = Enumerable.Repeat((byte)128, 72).ToArray();
        (ulong flatHash, bool isFlat) = VisualDuplicateService.ComputeDHash64(flatFrame);
        Assert.True(isFlat);
        Assert.Equal(0UL, flatHash);

        // Decreasing left-to-right gradient across every 9-pixel row sets all 64 bits.
        byte[] gradient = new byte[72];
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 9; x++)
                gradient[y * 9 + x] = (byte)(240 - x * 20);
        }

        (ulong gradHash, bool gradFlat) = VisualDuplicateService.ComputeDHash64(gradient);
        Assert.False(gradFlat);
        Assert.Equal(ulong.MaxValue, gradHash);
    }

    [Fact]
    public void HammingDistance_CountsDifferingBitsExactly()
    {
        Assert.Equal(0, VisualDuplicateService.HammingDistance(0xF0F0UL, 0xF0F0UL));
        Assert.Equal(8, VisualDuplicateService.HammingDistance(0xFF00UL, 0x0000UL));
        Assert.Equal(64, VisualDuplicateService.HammingDistance(ulong.MaxValue, 0UL));
    }

    [Fact]
    public void CompareFingerprints_RespectsDurationGuardFlatFramesAndThreshold()
    {
        var fpA = new VideoVisualFingerprint(1, 1, 1_000_000, 100, 600, [0xAAAAAAAAAAAAAAAUL, 0x555555555555555UL, 0UL, 0x123456789ABCDEFUL]);
        var fpClose = new VideoVisualFingerprint(2, 2, 900_000, 100, 610, [0xAAAAAAAAAAAAAAAUL, 0x555555555555557UL, 0UL, 0x123456789ABCDEFUL]);
        var fpFarDuration = new VideoVisualFingerprint(3, 3, 900_000, 100, 1800, [0xAAAAAAAAAAAAAAAUL, 0x555555555555555UL, 0UL, 0x123456789ABCDEFUL]);
        var fpSingleValid = new VideoVisualFingerprint(4, 4, 900_000, 100, 600, [0xAAAAAAAAAAAAAAAUL, 0UL, 0UL, 0UL]);

        (bool closeMatched, double closeDist) = VisualDuplicateService.CompareFingerprints(fpA, fpClose, maxDistance: 10);
        Assert.True(closeMatched);
        Assert.True(closeDist < 2);

        (bool durMatched, _) = VisualDuplicateService.CompareFingerprints(fpA, fpFarDuration, maxDistance: 10);
        Assert.False(durMatched);

        // Two multi-frame vectors only overlapping on 1 valid non-flat slot should not match falsely.
        var fpA2 = new VideoVisualFingerprint(5, 5, 100, 100, 600, [0xAAAAAAAAAAAAAAAUL, 0x555555555555555UL]);
        var fpB2 = new VideoVisualFingerprint(6, 6, 100, 100, 600, [0xAAAAAAAAAAAAAAAUL, 0UL]);
        (bool oneFrameMatched, _) = VisualDuplicateService.CompareFingerprints(fpSingleValid, fpSingleValid, maxDistance: 10);
        Assert.True(oneFrameMatched);
        (bool insufficientOverlap, _) = VisualDuplicateService.CompareFingerprints(fpA2, new VideoVisualFingerprint(7, 7, 100, 100, 600, [0UL, 0x555555555555555UL, 0x999999999999999UL]), maxDistance: 10);
        Assert.False(insufficientOverlap);
    }

    [Fact]
    public void ClusterGroups_TransitivelyGroupsAndRanksHighestQualityFirst()
    {
        ulong f1 = 0x1111111111111111UL;
        ulong f2 = 0x2222222222222222UL;
        ulong f3 = 0x3333333333333333UL;

        var lowRes = new VisualDuplicateCandidate(
            MovieId: 10,
            MediaFileId: 100,
            Code: "",
            Title: "Clip Low",
            FileName: "clip-low.mp4",
            FilePath: @"C:\media\clip-low.mp4",
            FileSize: 500_000_000,
            ResolutionWidth: 1280,
            ResolutionHeight: 720,
            DurationSeconds: 600,
            LibraryName: "Local",
            SourceType: "Local",
            Edition: null,
            Rating: 0,
            Favorite: false,
            Fingerprint: new(10, 100, 500_000_000, 1, 600, [f1, f2, f3]));

        // Differs by 3 bits per frame from lowRes -> transitive chain via midRes
        var midRes = new VisualDuplicateCandidate(
            MovieId: 11,
            MediaFileId: 101,
            Code: "",
            Title: "Clip Mid",
            FileName: "clip-mid.mp4",
            FilePath: @"C:\media\clip-mid.mp4",
            FileSize: 800_000_000,
            ResolutionWidth: 1920,
            ResolutionHeight: 1080,
            DurationSeconds: 600,
            LibraryName: "Local",
            SourceType: "Local",
            Edition: null,
            Rating: 0,
            Favorite: false,
            Fingerprint: new(11, 101, 800_000_000, 1, 600, [f1 ^ 0x7UL, f2 ^ 0x7UL, f3 ^ 0x7UL]));

        // Differs by 6 bits from lowRes (within maxDistance=4 from midRes) -> should cluster together with transitive union-find
        var highRes = new VisualDuplicateCandidate(
            MovieId: 12,
            MediaFileId: 102,
            Code: "",
            Title: "Clip 4K",
            FileName: "clip-4k.mp4",
            FilePath: @"C:\media\clip-4k.mp4",
            FileSize: 2_000_000_000,
            ResolutionWidth: 3840,
            ResolutionHeight: 2160,
            DurationSeconds: 600,
            LibraryName: "Local",
            SourceType: "Local",
            Edition: "字幕",
            Rating: 5,
            Favorite: true,
            Fingerprint: new(12, 102, 2_000_000_000, 1, 600, [f1 ^ 0x3FUL, f2 ^ 0x3FUL, f3 ^ 0x3FUL]));

        var unrelated = new VisualDuplicateCandidate(
            MovieId: 13,
            MediaFileId: 103,
            Code: "",
            Title: "Other",
            FileName: "other.mp4",
            FilePath: @"C:\media\other.mp4",
            FileSize: 300_000_000,
            ResolutionWidth: 1920,
            ResolutionHeight: 1080,
            DurationSeconds: 600,
            LibraryName: "Local",
            SourceType: "Local",
            Edition: null,
            Rating: 0,
            Favorite: false,
            Fingerprint: new(13, 103, 300_000_000, 1, 600, [~f1, ~f2, ~f3]));

        IReadOnlyList<VisualDuplicateGroupDto> groups = VisualDuplicateService.ClusterGroups(
            [lowRes, midRes, highRes, unrelated],
            maxDistance: 4);

        Assert.Single(groups);
        VisualDuplicateGroupDto group = groups[0];
        Assert.Equal(3, group.Count);
        Assert.Equal(12, group.Items[0].MovieId);
        Assert.Equal("建议保留", group.Items[0].Recommendation);
        Assert.NotEmpty(group.Items[0].RecommendationReasons);
        Assert.All(group.Items.Skip(1), item => Assert.Equal("候选清理", item.Recommendation));
    }

    [Fact]
    public async Task QueryCandidatesAsync_ExecutesCleanlyAgainstFreshDatabaseAndReadsIsFavoriteColumn()
    {
        string dataDir = Path.Combine(root, "data");
        Directory.CreateDirectory(dataDir);
        string dbPath = Path.Combine(dataDir, "LocalMediaManager.db");
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'LocalClip', 'Local', $now, $now);

                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(101, '', 'Sample No Code', 600, 0, 'Unmatched', $now, $now, $now);

                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, ResolutionWidth, ResolutionHeight, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(201, 101, 1, 'D:\Videos\LocalClip\sample.mp4', 'd:\videos\localclip\sample.mp4', 'sample.mp4', '.mp4', 104857600, 'Video', 'Local', 1, 'Exists', 600, 1920, 1080, $now, $now, $now);

                INSERT INTO UserMovieState(MovieId, UserRating, HasUserRating, IsFavorite, UpdatedAt)
                VALUES(101, 4, 1, 1, $now);
                """;
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var mediaStorage = new MediaStoragePathResolver(dbPath, root);
        var service = new VisualDuplicateService(dbPath, mediaStorage, locator, ffmpegSettings);

        List<VisualDuplicateService.DbMovieRow> rows = await service.QueryCandidatesAsync("uncoded", null, CancellationToken.None);

        Assert.Single(rows);
        Assert.Equal(101, rows[0].MovieId);
        Assert.Equal(201, rows[0].MediaFileId);
        Assert.True(rows[0].Favorite);
        Assert.Equal(4, rows[0].Rating);
        Assert.Equal(1920, rows[0].ResolutionWidth);
        Assert.Equal(1080, rows[0].ResolutionHeight);
        Assert.False(rows[0].HasCover);

        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO Images(MovieId, ImageType, FilePath, IsPrimary, Ownership, IsLocked, IsDerived, CreatedAt, UpdatedAt) VALUES(101, 'Poster', 'D:\\img\\cover.jpg', 1, 'Provider', 0, 0, $now, $now)";
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        List<VisualDuplicateService.DbMovieRow> rowsWithCover = await service.QueryCandidatesAsync("uncoded", null, CancellationToken.None);
        Assert.Single(rowsWithCover);
        Assert.True(rowsWithCover[0].HasCover);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

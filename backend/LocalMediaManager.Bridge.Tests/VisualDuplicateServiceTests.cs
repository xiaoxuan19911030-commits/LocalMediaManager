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

    [Fact]
    public void ComputePHash64_DistinguishesGradientsAndDetectsFlatFrames()
    {
        byte[] flat = Enumerable.Repeat((byte)128, 32 * 32).ToArray();
        var (_, flatIsFlat) = VisualDuplicateService.ComputePHash64(flat);
        Assert.True(flatIsFlat);

        byte[] horiz = new byte[32 * 32];
        byte[] vert = new byte[32 * 32];
        for (int y = 0; y < 32; y++)
        for (int x = 0; x < 32; x++)
        {
            horiz[y * 32 + x] = (byte)(x * 8);
            vert[y * 32 + x] = (byte)(y * 8);
        }

        var (hHash, hFlat) = VisualDuplicateService.ComputePHash64(horiz);
        var (vHash, vFlat) = VisualDuplicateService.ComputePHash64(vert);
        Assert.False(hFlat);
        Assert.False(vFlat);
        Assert.True(VisualDuplicateService.HammingDistance(hHash, vHash) > 8);
    }

    [Fact]
    public void BuildSampleTimestamps_ProducesExpectedCountsForModes()
    {
        double[] fast = VisualDuplicateService.BuildSampleTimestamps(3600, "fast");
        double[] cross = VisualDuplicateService.BuildSampleTimestamps(3600, "cross");
        double[] deep = VisualDuplicateService.BuildSampleTimestamps(3600, "deep");

        Assert.Equal(12, fast.Length);
        Assert.Equal(40, cross.Length);
        Assert.Equal(63, deep.Length);
        Assert.All(cross, t => Assert.InRange(t, 0.1, 3599.9));
    }

    [Fact]
    public void CompareDenseFingerprints_DetectsPartialOverlapAndOffsetMatchWhileRejectingDistinctParts()
    {
        ulong[] shared = Enumerable.Range(1, 24)
            .Select(i => 0x0F0F0F0F0F0F0F0FUL * (ulong)i ^ 0xA5A55A5A3C3CC3C3UL)
            .ToArray();

        // Movie A: 3600s full video sampled every ~150s
        var samplesA = Enumerable.Range(0, 24)
            .Select(i => new DenseFrameSample(100f + i * 145f, shared[i]))
            .ToArray();
        var fpA = new DenseVideoFingerprint(1, 10, 2_000_000_000, 10, 3600, 2, samplesA);

        // Movie B: 1800s truncated copy covering the first half of A's scenes
        var samplesShort = Enumerable.Range(0, 12)
            .Select(i => new DenseFrameSample(100f + i * 145f, shared[i]))
            .ToArray();
        var fpShort = new DenseVideoFingerprint(2, 20, 1_000_000_000, 10, 1800, 2, samplesShort);

        DenseMatchResult partial = VisualDuplicateService.CompareDenseFingerprints(fpA, fpShort, maxDistance: 10, mode: "cross");
        Assert.True(partial.Matched);
        Assert.Equal("partial_overlap", partial.MatchKind);
        Assert.True(partial.MatchedFrames >= 5);

        // Movie C: Same length but +30s intro added -> shifted timestamps
        var samplesShifted = Enumerable.Range(0, 24)
            .Select(i => new DenseFrameSample(130f + i * 145f, shared[i]))
            .ToArray();
        var fpShifted = new DenseVideoFingerprint(3, 30, 2_050_000_000, 10, 3630, 2, samplesShifted);

        DenseMatchResult shifted = VisualDuplicateService.CompareDenseFingerprints(fpA, fpShifted, maxDistance: 10, mode: "cross");
        Assert.True(shifted.Matched);
        Assert.Equal("offset_match", shifted.MatchKind);
        Assert.InRange(Math.Abs(shifted.EstimatedOffsetSeconds), 20, 40);

        // Movie D: Separate part (orthogonal bit patterns, no shared frames)
        var samplesPart2 = Enumerable.Range(0, 24)
            .Select(i => new DenseFrameSample(100f + i * 145f, ~shared[i]))
            .ToArray();
        var fpPart2 = new DenseVideoFingerprint(4, 40, 1_900_000_000, 10, 3600, 2, samplesPart2);

        DenseMatchResult distinct = VisualDuplicateService.CompareDenseFingerprints(fpA, fpPart2, maxDistance: 10, mode: "cross");
        Assert.False(distinct.Matched);
    }

    [Fact]
    public void ClusterDenseGroups_LshIndexesLargeSetAndIgnoresMegaBucketLogoHashes()
    {
        const ulong studioLogoHash = 0x1122334455667788UL;
        var candidates = new List<DenseCandidate>(420);

        for (int i = 0; i < 420; i++)
        {
            ulong seed = (ulong)(i + 1) * 0x9E3779B97F4A7C15UL;
            var samples = new DenseFrameSample[12];
            // First 2 frames simulate an identical studio opening logo across 30 videos (mega-bucket > 25)
            for (int s = 0; s < 12; s++)
            {
                ulong h = (i < 30 && s < 2)
                    ? studioLogoHash
                    : (seed ^ ((ulong)s * 0xBF58476D1CE4E5B9UL));
                samples[s] = new(30f + s * 60f, h);
            }

            // Force item 5 and item 350 to actually share all 12 frames (true duplicate)
            if (i == 350)
                samples = candidates[5].Fingerprint.Samples.ToArray();

            var row = new VisualDuplicateService.DbMovieRow(
                MovieId: 1000 + i,
                MediaFileId: 2000 + i,
                Code: "",
                Title: $"Video {i}",
                FileName: $"video-{i}.mp4",
                FilePath: $@"C:\media\video-{i}.mp4",
                FileSize: 500_000_000 + i * 1000L,
                ResolutionWidth: 1920,
                ResolutionHeight: 1080,
                DurationSeconds: 1200,
                LibraryName: "Local",
                SourceType: "Local",
                Edition: null,
                Rating: 0,
                Favorite: false,
                HasCover: true);
            candidates.Add(new(row, new(1000 + i, 2000 + i, row.FileSize, 1, 1200, 1, samples)));
        }

        IReadOnlyList<VisualDuplicateGroupDto> groups = VisualDuplicateService.ClusterDenseGroups(candidates, maxDistance: 10, mode: "cross");

        Assert.Single(groups);
        Assert.Equal(2, groups[0].Count);
        Assert.Contains(groups[0].Items, item => item.MovieId == 1005);
        Assert.Contains(groups[0].Items, item => item.MovieId == 1350);
    }

    [Fact]
    public void SaveAndLoadDenseIndex_RoundTripsBinaryV2Fingerprints()
    {
        string cacheDir = Path.Combine(root, "cache");
        string indexPath = Path.Combine(cacheDir, "fingerprints-v2.bin");
        var input = new Dictionary<long, DenseVideoFingerprint>
        {
            [42] = new(
                MovieId: 7,
                MediaFileId: 42,
                FileSize: 123_456_789,
                LastWriteTicks: 987_654_321,
                DurationSeconds: 2456.5,
                Tier: 2,
                Samples:
                [
                    new(12.5f, 0x0123456789ABCDEFUL),
                    new(1200.25f, 0xFEDCBA9876543210UL)
                ])
        };

        VisualDuplicateService.SaveDenseIndex(cacheDir, indexPath, input);
        Dictionary<long, DenseVideoFingerprint> loaded = VisualDuplicateService.LoadDenseIndex(indexPath);

        Assert.True(loaded.TryGetValue(42, out DenseVideoFingerprint? fp));
        Assert.NotNull(fp);
        Assert.Equal(7, fp.MovieId);
        Assert.Equal(123_456_789, fp.FileSize);
        Assert.Equal(987_654_321, fp.LastWriteTicks);
        Assert.Equal(2456.5, fp.DurationSeconds, 3);
        Assert.Equal((byte)2, fp.Tier);
        Assert.Equal(2, fp.Samples.Count);
        Assert.Equal(0x0123456789ABCDEFUL, fp.Samples[0].Hash);
        Assert.Equal(1200.25f, fp.Samples[1].Second, 2);
    }

    [Fact]
    public void ClusterDenseGroups_PrefersFullLengthWithinToleranceAndAligns3PlusClusterFrames()
    {
        ulong baseHash = 0x1111111111111111UL;
        ulong altHash = 0x2222222222222222UL;

        // Movie 1: 17:37 (1057s), 1080p, high bitrate -> full-length highest quality -> should beat longer blurry 18:35 AND shorter crisp 09:44
        var crispFull = new VisualDuplicateService.DbMovieRow(1, 10, "", "Full Crisp", "full-crisp.mp4", @"C:\v\full-crisp.mp4",
            424_000_000, 1920, 1080, 1057, "Local", "Local", null, 0, false, true);
        // Movie 2: 18:35 (1115s), 480p, low bitrate (longer due to intro/outro padding, still within completeness tolerance of 1115s)
        var blurryPadded = new VisualDuplicateService.DbMovieRow(2, 20, "", "Blurry Padded", "blurry.mp4", @"C:\v\blurry.mp4",
            55_000_000, 854, 480, 1115, "Local", "Local", null, 0, false, true);
        // Movie 3: 09:44 (584s), 1080p, ultra bitrate (incomplete cut -> loses CompletenessTier)
        var shortCrisp = new VisualDuplicateService.DbMovieRow(3, 30, "", "Short Cut", "short.mp4", @"C:\v\short.mp4",
            368_000_000, 1920, 1080, 584, "Local", "Local", null, 0, false, true);

        // Offset timeline: crispFull@120s == blurryPadded@150s == shortCrisp@45s
        DenseCandidate c1 = new(crispFull, new(1, 10, crispFull.FileSize, 1, 1057, 1, [
            new(120f, baseHash), new(240f, altHash), new(360f, baseHash ^ 0x3UL),
        ]));
        DenseCandidate c2 = new(blurryPadded, new(2, 20, blurryPadded.FileSize, 1, 1115, 1, [
            new(150f, baseHash), new(270f, altHash), new(390f, baseHash ^ 0x3UL),
        ]));
        DenseCandidate c3 = new(shortCrisp, new(3, 30, shortCrisp.FileSize, 1, 584, 1, [
            new(45f, baseHash), new(165f, altHash), new(285f, baseHash ^ 0x3UL),
        ]));

        IReadOnlyList<VisualDuplicateGroupDto> groups = VisualDuplicateService.ClusterDenseGroups([blurryPaddedCandidate(c2), c3, c1], maxDistance: 10, mode: "all");
        VisualDuplicateGroupDto group = Assert.Single(groups);
        Assert.Equal(3, group.Count);
        Assert.Equal(1, group.Items[0].MovieId);

        IReadOnlyList<VisualDuplicateGroupDto> twoGroups = VisualDuplicateService.ClusterDenseGroups([c3, c1], maxDistance: 10, mode: "all");
        VisualDuplicateGroupDto twoGroup = Assert.Single(twoGroups);
        Assert.Equal(1, twoGroup.Items[0].MovieId);
        Assert.Contains("时长更完整", twoGroup.Items[0].RecommendationReasons);

        var byMovie = group.Items.ToDictionary(i => i.MovieId);
        // Same offset relationship preserved from BFS anchor alignment
        double anchorSec = byMovie[1].MatchedSecond!.Value;
        Assert.Equal(Math.Round(anchorSec + 30d, 1), byMovie[2].MatchedSecond!.Value, 1);
        Assert.Equal(Math.Round(anchorSec - 75d, 1), byMovie[3].MatchedSecond!.Value, 1);

        static DenseCandidate blurryPaddedCandidate(DenseCandidate c) => c;
    }

    [Fact]
    public async Task NotifyMoviesDeleted_PreservesSurvivingMultiFileWhenMediaFileIdsProvidedAndSyncsUpdates()
    {
        string subRoot = Path.Combine(root, "sync-prune-root");
        string dataDir = Path.Combine(subRoot, "data");
        Directory.CreateDirectory(dataDir);
        string dbPath = Path.Combine(dataDir, "LocalMediaManager.db");
        await DatabaseUpgradeRunner.InitializeFreshAsync(subRoot);
        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'LocalClip', 'Local', $now, $now);
                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(1, '', 'Keep Multi', 600, 0, 'Unmatched', $now, $now, $now),
                      (2, '', 'Other Dup', 600, 0, 'Unmatched', $now, $now, $now);
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(10, 1, 1, 'C:\v\keep-a.mp4', 'c:\v\keep-a.mp4', 'keep-a.mp4', '.mp4', 100, 'Video', 'Local', 1, 'Present', 600, $now, $now, $now),
                      (11, 1, 1, 'C:\v\del-b.mp4',  'c:\v\del-b.mp4',  'del-b.mp4',  '.mp4', 100, 'Video', 'Local', 0, 'Present', 600, $now, $now, $now),
                      (20, 2, 1, 'C:\v\other.mp4',  'c:\v\other.mp4',  'other.mp4',  '.mp4', 100, 'Video', 'Local', 1, 'Present', 600, $now, $now, $now);
                """;
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var mediaStorage = new MediaStoragePathResolver(dbPath, root);
        var service = new VisualDuplicateService(dbPath, mediaStorage, locator, ffmpegSettings);

        // Seed latestStatus via private reflection or GetStatusSyncedAsync after UpdateRenamedItem/NotifyMoviesDeleted
        var field = typeof(VisualDuplicateService).GetField("latestStatus", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var item10 = new VisualDuplicateItemDto(1, 10, "", "Keep Multi", "keep-a.mp4", @"C:\v\keep-a.mp4", 100, 1920, 1080, 600, 1300, "Local", "Local", null, 0, false, "建议保留", [], true, 120);
        var item11 = new VisualDuplicateItemDto(1, 11, "", "Keep Multi", "del-b.mp4", @"C:\v\del-b.mp4", 100, 1920, 1080, 600, 1300, "Local", "Local", null, 0, false, "候选清理", [], true, 120);
        var item20 = new VisualDuplicateItemDto(2, 20, "", "Other Dup", "other.mp4", @"C:\v\other.mp4", 100, 1920, 1080, 600, 1300, "Local", "Local", null, 0, false, "候选清理", [], true, 120);
        var seeded = new VisualDuplicateStatusDto("Completed", "all", null, 10, 3, 3, 0, 3, 0, true, now, null,
            [new VisualDuplicateGroupDto("g1", 98.5, 2, 3, [item10, item11, item20], "same_length", 3, 3, 0)]);
        field.SetValue(service, seeded);

        // Deleting mediaFileId=11 for preserved movieId=1 drops ONLY item11 and keeps item10 + item20!
        service.NotifyMoviesDeleted([1], [11]);
        VisualDuplicateStatusDto afterPartial = service.GetStatus();
        VisualDuplicateGroupDto survivingGroup = Assert.Single(afterPartial.Groups);
        Assert.Equal([10L, 20L], survivingGroup.Items.Select(i => i.MediaFileId).ToArray());

        service.UpdateRenamedItem(1, 10, "Renamed Title", "renamed-a.mp4", @"C:\v\renamed-a.mp4");
        VisualDuplicateItemDto renamed = Assert.Single(service.GetStatus().Groups[0].Items, i => i.MediaFileId == 10);
        Assert.Equal("Renamed Title", renamed.Title);
        Assert.Equal("renamed-a.mp4", renamed.FileName);

        // Deleting entire movie 2 drops item20, leaving < 2 items so the group is pruned completely!
        service.NotifyMoviesDeleted([2]);
        Assert.Empty((await service.GetStatusSyncedAsync(CancellationToken.None)).Groups);
    }

    [Fact]
    public async Task RunningProgressCapsBelow100AndRunScanLogsCacheHitsAndMissingFiles()
    {
        string subRoot = Path.Combine(root, "visual-task-log-root");
        string dataDir = Path.Combine(subRoot, "data");
        Directory.CreateDirectory(dataDir);
        string dbPath = Path.Combine(dataDir, "LocalMediaManager.db");
        await DatabaseUpgradeRunner.InitializeFreshAsync(subRoot);

        string cachedVideo = Path.Combine(subRoot, "cached.mp4");
        await File.WriteAllBytesAsync(cachedVideo, new byte[256]);
        var cachedFi = new FileInfo(cachedVideo);
        string missingVideo = Path.Combine(subRoot, "missing-removed.mp4");
        string now = DateTimeOffset.UtcNow.ToString("O");

        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id, Name, LibraryType, CreatedAt, UpdatedAt)
                VALUES(1, 'LocalClip', 'Local', $now, $now);
                INSERT INTO Movies(Id, Code, Title, DurationSeconds, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
                VALUES(1, '', 'Cached Movie', 600, 0, 'Unmatched', $now, $now, $now),
                      (2, '', 'Missing Movie', 600, 0, 'Unmatched', $now, $now, $now);
                INSERT INTO MediaFiles(Id, MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, LastSeenAt, CreatedAt, UpdatedAt)
                VALUES(10, 1, 1, $p1, $p1, 'cached.mp4', '.mp4', 256, 'Video', 'Local', 1, 'Present', 600, $now, $now, $now),
                      (11, 2, 1, $p2, $p2, 'missing-removed.mp4', '.mp4', 256, 'Video', 'Local', 1, 'Present', 600, $now, $now, $now);
                """;
            cmd.Parameters.AddWithValue("$now", now);
            cmd.Parameters.AddWithValue("$p1", cachedVideo);
            cmd.Parameters.AddWithValue("$p2", missingVideo);
            await cmd.ExecuteNonQueryAsync();
        }
        SqliteConnection.ClearAllPools();

        var locator = new FfmpegLocator(dbPath, root, searchEnvironmentPath: false);
        var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
        var mediaStorage = new MediaStoragePathResolver(dbPath, root);
        string cacheDir = await mediaStorage.ResolveVisualFingerprintCacheDirectoryAsync(CancellationToken.None);
        string binPath = Path.Combine(cacheDir, "fingerprints-v2.bin");
        string cropBinPath = Path.Combine(cacheDir, "fingerprints-crop-v1.bin");
        var fp = new DenseVideoFingerprint(
            1, 10, cachedFi.Length, cachedFi.LastWriteTimeUtc.Ticks, 600d, 2,
            [new(10f, 0x1111111111111111UL), new(20f, 0x2222222222222222UL), new(30f, 0x3333333333333333UL)]);
        VisualDuplicateService.SaveDenseIndex(cacheDir, binPath, new Dictionary<long, DenseVideoFingerprint> { [10L] = fp });
        VisualDuplicateService.SaveDenseIndex(cacheDir, cropBinPath, new Dictionary<long, DenseVideoFingerprint> { [10L] = fp });

        var service = new VisualDuplicateService(dbPath, mediaStorage, locator, ffmpegSettings);
        var createMethod = typeof(VisualDuplicateService).GetMethod("TryCreateVisualTaskAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var updateMethod = typeof(VisualDuplicateService).GetMethod("TryUpdateVisualTaskProgressAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var runMethod = typeof(VisualDuplicateService).GetMethod("RunScanAsync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;

        long? taskId = await (Task<long?>)createMethod.Invoke(service, ["VisualDuplicateScan", "测试视觉查重", CancellationToken.None])!;
        Assert.NotNull(taskId);

        // Even when done == total during active execution, Running task progress must stay < 100.
        await (Task)updateMethod.Invoke(service, [taskId, "clustering", 2947, 2947, "聚类中"])!;
        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Status, Progress FROM Tasks WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", taskId.Value);
            await using var r = await cmd.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            Assert.Equal("Running", r.GetString(0));
            Assert.True(r.GetDouble(1) <= 99d);
        }

        // End-to-end RunScanAsync with 1 cached video + 1 missing video should log cache hit and reach Completed.
        await (Task)runMethod.Invoke(service, ["all", null, 10, "cross", 1, "unused-ffmpeg", taskId, CancellationToken.None])!;
        VisualDuplicateStatusDto status = service.GetStatus();
        Assert.Equal("Completed", status.State);
        Assert.Equal(2, status.Processed);
        Assert.Equal(1, status.CachedHits);

        await using (var conn = new SqliteConnection($"Data Source={dbPath}"))
        {
            await conn.OpenAsync();
            await using var taskCmd = conn.CreateCommand();
            taskCmd.CommandText = "SELECT Status, Progress, TotalItems, CompletedItems FROM Tasks WHERE Id=$id";
            taskCmd.Parameters.AddWithValue("$id", taskId.Value);
            await using (var r = await taskCmd.ExecuteReaderAsync())
            {
                Assert.True(await r.ReadAsync());
                Assert.Equal("Completed", r.GetString(0));
                Assert.Equal(100d, r.GetDouble(1));
                Assert.Equal(2, r.GetInt32(2));
                Assert.Equal(2, r.GetInt32(3));
            }

            await using var logCmd = conn.CreateCommand();
            logCmd.CommandText = "SELECT Message FROM TaskLogs WHERE TaskId=$id ORDER BY Id";
            logCmd.Parameters.AddWithValue("$id", taskId.Value);
            var logs = new List<string>();
            await using var lr = await logCmd.ExecuteReaderAsync();
            while (await lr.ReadAsync()) logs.Add(lr.GetString(0));
            Assert.Contains(logs, m => m.Contains("缓存命中 1"));
            Assert.Contains(logs, m => m.Contains("缺失跳过 1"));
            Assert.Contains(logs, m => m.Contains("扫描完成"));
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); } catch { }
    }
}

using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MetadataHealthRulesAndIgnoreTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-health-rules-ignore-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "test.db");
    private string StorageRoot => Path.Combine(root, "MediaStorage");
    private string InstallRoot => Path.Combine(root, "Install");

    private const string Now = "2026-12-05T00:00:00Z";

    [Fact]
    public async Task CustomEnabledFieldsSynchronizeAcrossHealthDashboardWallAndSmartOrganization()
    {
        Scenario scenario = await CreateScenarioAsync();
        await AddCompleteMovie1Async(scenario, withActor: false, withDirector: false);

        MetadataHealthAnalysisService healthService = CreateHealthService(scenario);
        SettingsSaveCoordinator coordinator = CreateCoordinator(scenario);

        MetadataHealthSummary beforeHealth = await healthService.GetAsync();
        Assert.Equal(0, beforeHealth.CompleteMovies);
        Assert.Equal(1, beforeHealth.IncompleteMovies);

        DashboardDto beforeDashboard = await ProductReader.ReadDashboardAsync(scenario.Database, "http://localhost", beforeHealth);
        Assert.Equal(1, beforeDashboard.PendingMetadataCount);

        MediaPageDto beforeWall = await ProductReader.AdvancedSearchAsync(
            scenario.Database, "http://localhost", "", null, null, null, null, null, null, null, null, 0,
            "all", "all", "all", "incomplete", null, "newest", 24, 0);
        Assert.Equal(1, beforeWall.Total);

        SmartOrganizationReportDto beforeOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50, CancellationToken.None, forceRefresh: true);
        Assert.Contains(beforeOrg.Issues, issue => issue.MovieId == 1 && issue.Detail.Contains("演员"));

        // Disable 'actors' rule via SettingsSaveCoordinator
        IReadOnlyList<string> withoutActors = MetadataHealthRules.DefaultEnabledFields.Where(key => key != "actors").ToArray();
        await coordinator.SaveMetadataHealthRulesAsync(withoutActors);

        MetadataHealthSummary afterDisableHealth = await healthService.GetAsync();
        Assert.Equal(withoutActors, afterDisableHealth.EnabledFields);
        Assert.Equal(1, afterDisableHealth.CompleteMovies);
        Assert.Equal(0, afterDisableHealth.IncompleteMovies);

        DashboardDto afterDisableDashboard = await ProductReader.ReadDashboardAsync(scenario.Database, "http://localhost", afterDisableHealth);
        Assert.Equal(0, afterDisableDashboard.PendingMetadataCount);
        Assert.Equal(1, afterDisableDashboard.CompleteMetadataCount);

        MediaPageDto afterDisableWall = await ProductReader.AdvancedSearchAsync(
            scenario.Database, "http://localhost", "", null, null, null, null, null, null, null, null, 0,
            "all", "all", "all", "incomplete", null, "newest", 24, 0);
        Assert.Equal(0, afterDisableWall.Total);

        SmartOrganizationReportDto afterDisableOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50);
        Assert.DoesNotContain(afterDisableOrg.Issues, issue => issue.Category == "metadata" && issue.MovieId == 1);

        // Enable optional 'director' rule -> movie 1 lacks director so it becomes incomplete again
        string[] withDirector = [.. withoutActors, "director"];
        await coordinator.SaveMetadataHealthRulesAsync(withDirector);

        MetadataHealthSummary afterEnableDirectorHealth = await healthService.GetAsync();
        Assert.Equal(0, afterEnableDirectorHealth.CompleteMovies);
        Assert.Equal(1, afterEnableDirectorHealth.IncompleteMovies);

        SmartOrganizationReportDto afterEnableDirectorOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50);
        Assert.Contains(afterEnableDirectorOrg.Issues, issue => issue.Category == "metadata" && issue.MovieId == 1 && issue.Detail.Contains("导演"));
    }

    [Fact]
    public async Task IgnoringAndUnignoringMovieSynchronizesDashboardSmartOrganizationAndWallFilter()
    {
        Scenario scenario = await CreateScenarioAsync();
        await AddCompleteMovie1Async(scenario, withActor: false, withDirector: false);

        MetadataHealthAnalysisService healthService = CreateHealthService(scenario);

        MetadataHealthIgnoreResult ignoreResult = await MetadataHealthRules.UpdateIgnoredMovieIdsAsync(scenario.Database, [1L], ignore: true);
        Assert.True(ignoreResult.Changed);
        Assert.Equal(1, ignoreResult.TotalIgnoredCount);
        SmartOrganizationReader.Invalidate(scenario.Database);
        healthService.Invalidate();

        MetadataHealthSummary ignoredHealth = await healthService.GetAsync();
        Assert.Equal(0, ignoredHealth.IncompleteMovies);

        DashboardDto ignoredDashboard = await ProductReader.ReadDashboardAsync(scenario.Database, "http://localhost", ignoredHealth);
        Assert.Equal(0, ignoredDashboard.PendingMetadataCount);

        MediaPageDto ignoredWall = await ProductReader.AdvancedSearchAsync(
            scenario.Database, "http://localhost", "", null, null, null, null, null, null, null, null, 0,
            "all", "all", "all", "incomplete", null, "newest", 24, 0);
        Assert.Equal(0, ignoredWall.Total);

        SmartOrganizationReportDto ignoredOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50);
        Assert.Equal(0, ignoredOrg.Categories.Single(c => c.Key == "metadata").Count);
        Assert.DoesNotContain(ignoredOrg.Issues, issue => issue.Category == "metadata" && issue.MovieId == 1);
        Assert.NotNull(ignoredOrg.IgnoredMetadataIssues);
        Assert.Contains(ignoredOrg.IgnoredMetadataIssues!, issue => issue.Category == "metadata" && issue.MovieId == 1);

        // Unignore -> back to incomplete across all views
        MetadataHealthIgnoreResult unignoreResult = await MetadataHealthRules.UpdateIgnoredMovieIdsAsync(scenario.Database, [1L], ignore: false);
        Assert.True(unignoreResult.Changed);
        Assert.Equal(0, unignoreResult.TotalIgnoredCount);
        SmartOrganizationReader.Invalidate(scenario.Database);
        healthService.Invalidate();

        MetadataHealthSummary restoredHealth = await healthService.GetAsync();
        Assert.Equal(1, restoredHealth.IncompleteMovies);

        DashboardDto restoredDashboard = await ProductReader.ReadDashboardAsync(scenario.Database, "http://localhost", restoredHealth);
        Assert.Equal(1, restoredDashboard.PendingMetadataCount);

        MediaPageDto restoredWall = await ProductReader.AdvancedSearchAsync(
            scenario.Database, "http://localhost", "", null, null, null, null, null, null, null, null, 0,
            "all", "all", "all", "incomplete", null, "newest", 24, 0);
        Assert.Equal(1, restoredWall.Total);

        SmartOrganizationReportDto restoredOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50);
        Assert.Equal(1, restoredOrg.Categories.Single(c => c.Key == "metadata").Count);
        Assert.Contains(restoredOrg.Issues, issue => issue.Category == "metadata" && issue.MovieId == 1);
        Assert.Empty(restoredOrg.IgnoredMetadataIssues ?? []);
    }

    [Fact]
    public async Task SettingWallDisplayFromScreenshotUpdatesCompletenessDashboardSnapshotAndExposesFileHash()
    {
        Scenario scenario = await CreateScenarioAsync();
        await AddCompleteMovie1Async(scenario, withActor: true, withDirector: false, withPoster: false);

        string screenshotPath = Path.Combine(scenario.StorageRoot, "Screenshots", "TEST-001", "shot-1.png");
        WritePng(screenshotPath, 96, 64, SKColors.SteelBlue);
        ImageValidationResult shotValidation = await ImageFileValidator.ValidateAsync(screenshotPath, null, CancellationToken.None);
        Assert.True(shotValidation.Valid);
        await ExecuteAsync(scenario.Database, """
            INSERT INTO Images(Id,MovieId,ImageType,FilePath,Width,Height,FileSize,FileHash,IsPrimary,Ownership,IsLocked,IsDerived,ValidationStatus,CreatedAt,UpdatedAt)
            VALUES(50,1,'Screenshot',$path,$w,$h,$size,$hash,1,'Generated',0,0,'Valid',$at,$at)
            """, ("$path", screenshotPath), ("$w", shotValidation.Width), ("$h", shotValidation.Height),
            ("$size", shotValidation.FileSize), ("$hash", shotValidation.Sha256), ("$at", Now));

        var resolver = new MediaStoragePathResolver(scenario.Database, scenario.Root);
        var healthService = new MetadataHealthAnalysisService(scenario.Database, resolver);
        await healthService.GetAsync();
        await using var snapshots = new DashboardSnapshotService(scenario.Database, "http://localhost", healthService, scenario.Root);

        // Prime initial snapshot and SmartOrganization cache while poster is missing
        DashboardDto? beforeSnapshot = await snapshots.GetSnapshotAsync(force: false);
        Assert.NotNull(beforeSnapshot);
        Assert.Equal(1, beforeSnapshot.PendingMetadataCount);
        // Metadata category no longer includes image deficits; cover issues appear under "images".
        SmartOrganizationReportDto beforeMetaOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "metadata", 50, CancellationToken.None, forceRefresh: true);
        Assert.DoesNotContain(beforeMetaOrg.Issues, issue => issue.MovieId == 1 && issue.Detail.Contains("封面"));
        SmartOrganizationReportDto beforeOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "images", 50, CancellationToken.None, forceRefresh: true);
        Assert.Contains(beforeOrg.Issues, issue => issue.Category == "images" && issue.MovieId == 1 && issue.Detail.Contains("封面"));

        // Promote screenshot to wall cover ('GeneratedCard' with SourceProvider='ManualDisplay')
        var workflow = new ImageWorkflowService(scenario.Database, scenario.StorageRoot, resolver);
        ImageDisplaySelectionResult displayResult = await workflow.SetDisplayFromScreenshotAsync(
            1, 50, new ImageDisplaySelectionCommand(Confirmed: true, Target: "wall"));
        Assert.True(displayResult.Changed);
        healthService.Invalidate();

        // DashboardSnapshotService must rebuild on next non-force call because LibraryCacheVersion.MetadataVersion bumped
        DashboardDto? afterSnapshot = await snapshots.GetSnapshotAsync(force: false);
        Assert.NotNull(afterSnapshot);
        Assert.Equal(0, afterSnapshot.PendingMetadataCount);
        Assert.Equal(1, afterSnapshot.CompleteMetadataCount);

        // SmartOrganizationReader cache must be invalidated immediately too
        SmartOrganizationReportDto afterOrg = await SmartOrganizationReader.ReadAsync(scenario.Database, "images", 50);
        Assert.DoesNotContain(afterOrg.Issues, issue => issue.Category == "images" && issue.MovieId == 1);

        // ImageAssetService returns FileHash for stills/display dedup
        var assetService = new ImageAssetService(scenario.Database, scenario.StorageRoot);
        IReadOnlyList<ImageAssetDto> assets = await assetService.ReadMovieAssetsAsync(1, "http://localhost");
        Assert.Contains(assets, asset => asset.Type == "GeneratedCard" && !string.IsNullOrWhiteSpace(asset.FileHash));
        Assert.Contains(assets, asset => asset.Id == 50 && string.Equals(asset.FileHash, shotValidation.Sha256, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ForceDashboardRefreshUpdatesAnalyzedAtAndMissingOrGifImagesDoNotEmitCoverUrl()
    {
        Scenario scenario = await CreateScenarioAsync();
        await AddCompleteMovie1Async(scenario, withActor: true, withDirector: false, withPoster: false);
        await ExecuteAsync(scenario.Database, "DELETE FROM Images WHERE MovieId = 1;");

        // Attach a Missing Poster and a Valid GIF to verify CoverUrl stays null and avoids wall 404s.
        string gifPath = Path.Combine(scenario.StorageRoot, "GIF", "TEST-001.gif");
        Directory.CreateDirectory(Path.GetDirectoryName(gifPath)!);
        await File.WriteAllBytesAsync(gifPath, new byte[] { 0x47, 0x49, 0x46 });
        await ExecuteAsync(scenario.Database, """
            INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,ValidationStatus,CreatedAt,UpdatedAt)
            VALUES (1,'Poster',$missingPoster,1,'Missing',$at,$at),
                   (1,'GIF',$gifPath,0,'Valid',$at,$at)
            """, ("$missingPoster", Path.Combine(scenario.StorageRoot, "Posters", "missing.jpg")), ("$gifPath", gifPath), ("$at", Now));

        MediaPageDto wall = await ProductReader.AdvancedSearchAsync(
            scenario.Database, "http://localhost", "", null, null, null, null, null, null, null, null, 0,
            "all", "all", "all", "all", null, "newest", 24, 0);
        MediaCardDto card = Assert.Single(wall.Items, item => item.DataId == 1);
        Assert.Null(card.CoverUrl);

        var resolver = new MediaStoragePathResolver(scenario.Database, scenario.Root);
        var healthService = new MetadataHealthAnalysisService(scenario.Database, resolver);
        await healthService.GetAsync();
        await using var snapshots = new DashboardSnapshotService(scenario.Database, "http://localhost", healthService, scenario.Root);

        DashboardDto? first = await snapshots.GetSnapshotAsync(force: false);
        Assert.NotNull(first);
        DateTimeOffset firstAnalyzedAt = DateTimeOffset.Parse(first.MetadataHealth.AnalyzedAt);

        await Task.Delay(30);
        DashboardDto? forced = await snapshots.GetSnapshotAsync(force: true);
        Assert.NotNull(forced);
        Assert.True(DateTimeOffset.Parse(forced.MetadataHealth.AnalyzedAt) > firstAnalyzedAt);
    }

    private async Task<Scenario> CreateScenarioAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Database)!);
        Directory.CreateDirectory(StorageRoot);
        Directory.CreateDirectory(InstallRoot);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0010_DeletedMovieRatings.sql",
            "0011_RemoveRatingRetentionClearSetting.sql", "0012_MediaStorageSettings.sql",
            "0014_ActorProfileFields.sql", "0015_LibraryTypesAndLocalMedia.sql",
            "0016_MovieCoverCropSettings.sql", "0017_GeneratedCoverFallback.sql",
            "0019_LibrarySourceAvailability.sql", "0020_MediaFileIdentity.sql",
            "0027_TaskHistoryDismissals.sql",
        }) {
            await using SqliteCommand migration = connection.CreateCommand();
            migration.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await migration.ExecuteNonQueryAsync();
        }
        await ExecuteAsync(connection, """
            CREATE TABLE Directors (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Name TEXT NOT NULL,
                NormalizedName TEXT NOT NULL COLLATE NOCASE UNIQUE
            );
            CREATE TABLE MovieDirectors (
                MovieId INTEGER NOT NULL REFERENCES Movies(Id) ON DELETE CASCADE,
                DirectorId INTEGER NOT NULL REFERENCES Directors(Id) ON DELETE CASCADE,
                PRIMARY KEY(MovieId, DirectorId)
            );
            """);
        await ExecuteAsync(connection, "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,AvailabilityStatus) VALUES(1,'Standard',1,0,$at,$at,'Standard','Online')", ("$at", Now));
        await ExecuteAsync(connection, """
            INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
            VALUES(1,'TEST-001','Standard title','2026-01-01',3600,1,'complete','Test',$at,$at,$at)
            """, ("$at", Now));
        await ExecuteAsync(connection, """
            INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
            VALUES(1,1,$standard,$standard,'TEST-001.mp4',1,'Video','Test',1,'Present',3600,$at,$at)
            """, ("$standard", Path.Combine(root, "TEST-001.mp4")), ("$at", Now));
        await ExecuteAsync(connection, "UPDATE AppSettings SET ValueJson=$value,UpdatedAt=$at WHERE Key='mediaStorage.rootPath'",
            ("$value", JsonSerializer.Serialize(StorageRoot)), ("$at", Now));
        return new(Database, root, StorageRoot);
    }

    private async Task AddCompleteMovie1Async(Scenario scenario, bool withActor = true, bool withDirector = false, bool withPoster = true)
    {
        string fanart = Path.Combine(scenario.StorageRoot, "Fanart", "TEST-001.png");
        string nfo = Path.Combine(scenario.StorageRoot, "NFO", "TEST-001", "TEST-001.nfo");
        WritePng(fanart, 80, 60, SKColors.DarkSlateGray);
        Directory.CreateDirectory(Path.GetDirectoryName(nfo)!);
        await File.WriteAllTextAsync(nfo, "<movie><title>Standard title</title></movie>");

        await ExecuteAsync(scenario.Database, "INSERT OR IGNORE INTO Studios(Id,Name,NormalizedName) VALUES(1,'Studio','STUDIO'); INSERT OR IGNORE INTO MovieStudios(MovieId,StudioId,RelationType) VALUES(1,1,'Studio')");
        await ExecuteAsync(scenario.Database, "INSERT OR IGNORE INTO Genres(Id,Name,NormalizedName) VALUES(1,'Drama','DRAMA'); INSERT OR IGNORE INTO MovieGenres(MovieId,GenreId) VALUES(1,1)");
        await ExecuteAsync(scenario.Database, "INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,ValidationStatus,CreatedAt,UpdatedAt) VALUES(1,'Fanart',$fanart,1,'Valid',$at,$at)",
            ("$fanart", fanart), ("$at", Now));
        await ExecuteAsync(scenario.Database, "UPDATE Movies SET NfoPath=$nfo,UpdatedAt=$at WHERE Id=1", ("$nfo", nfo), ("$at", Now));

        if (withPoster) {
            string poster = Path.Combine(scenario.StorageRoot, "Posters", "TEST-001.png");
            WritePng(poster, 48, 72, SKColors.RoyalBlue);
            await ExecuteAsync(scenario.Database, "INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,ValidationStatus,CreatedAt,UpdatedAt) VALUES(1,'Poster',$poster,1,'Valid',$at,$at)",
                ("$poster", poster), ("$at", Now));
        }

        if (withActor) {
            await ExecuteAsync(scenario.Database, "INSERT OR IGNORE INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'Actor','ACTOR','Test',$at,$at); INSERT OR IGNORE INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,1,'',0)",
                ("$at", Now));
        }

        if (withDirector) {
            await ExecuteAsync(scenario.Database, "INSERT OR IGNORE INTO Directors(Id,Name,NormalizedName) VALUES(1,'Director','DIRECTOR'); INSERT OR IGNORE INTO MovieDirectors(MovieId,DirectorId) VALUES(1,1)");
        }
    }

    private MetadataHealthAnalysisService CreateHealthService(Scenario scenario) =>
        new(scenario.Database, new MediaStoragePathResolver(scenario.Database, scenario.Root));

    private SettingsSaveCoordinator CreateCoordinator(Scenario scenario) =>
        new(scenario.Database,
            InstallRoot,
            Path.Combine(root, "legacy.db"),
            new MetadataProviderSettingsService(scenario.Database),
            new NfoService(scenario.Database, new MediaStoragePathResolver(scenario.Database, scenario.Root)),
            new PlaybackSettingsService(scenario.Database, Path.Combine(root, "legacy.db")));

    private static void WritePng(string path, int width, int height, SKColor color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(color);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
    }

    private static async Task ExecuteAsync(string database, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var connection = new SqliteConnection($"Data Source={database}");
        await connection.OpenAsync();
        await ExecuteAsync(connection, sql, parameters);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object? value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private sealed record Scenario(string Database, string Root, string StorageRoot);

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }
}

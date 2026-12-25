using System.Text;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Dev367V1FixesTests
{
    [Fact]
    public void SubtitleCat_ParseSearchResults_MatchesExactCodeBoundaryOnly()
    {
        string html = """
            <table>
              <tr><td><a href="subs/12345/SSIS-286.html">SSIS-286.mp4</a></td></tr>
              <tr><td><a href="subs/99999/SSIS-2860.html">SSIS-2860.mp4</a></td></tr>
              <tr><td><a href="subs/88888/ABP-123.html">ABP-123.mp4</a></td></tr>
            </table>
            """;

        var matches = SubtitleCatSyncService.ParseSearchResultsHtml(html, "SSIS-286");
        Assert.Single(matches);
        Assert.Equal("https://www.subtitlecat.com/subs/12345/SSIS-286.html", matches[0].DetailUrl);
    }

    [Fact]
    public void SubtitleCat_ParseDetailSimplifiedChineseLinks_ExtractsZhCnOnly()
    {
        string html = """
            <a id="download_zh-CN" href="/subs/12345/SSIS-286-zh-CN.srt">Download</a>
            <a id="download_en" href="/subs/12345/SSIS-286-en.srt">Download EN</a>
            <a href="https://evil.example.com/subs/SSIS-286-zh-CN.srt">Bad</a>
            """;

        var candidates = SubtitleCatSyncService.ParseDetailSimplifiedChineseLinksHtml(
            html,
            "https://www.subtitlecat.com/subs/12345/SSIS-286.html",
            "SSIS-286",
            "SSIS-286");

        Assert.Single(candidates);
        Assert.Equal("简体中文", candidates[0].Language);
        Assert.Equal("https://www.subtitlecat.com/subs/12345/SSIS-286-zh-CN.srt", candidates[0].DownloadUrl);
        Assert.Equal("SSIS-286-zh-CN.srt", candidates[0].FileName);
    }

    [Fact]
    public void SubtitleCat_LooksLikeValidSubtitleContent_RejectsHtmlAndAcceptsSrt()
    {
        byte[] validSrt = Encoding.UTF8.GetBytes("1\n00:00:01,000 --> 00:00:03,000\n你好世界\n");
        byte[] htmlPage = Encoding.UTF8.GetBytes("<!DOCTYPE html><html><body>Cloudflare</body></html>");

        Assert.True(SubtitleCatSyncService.LooksLikeValidSubtitleContent(validSrt));
        Assert.False(SubtitleCatSyncService.LooksLikeValidSubtitleContent(htmlPage));
        Assert.False(SubtitleCatSyncService.IsAllowedSubtitleCatUrl("http://127.0.0.1/test.srt"));
        Assert.True(SubtitleCatSyncService.IsAllowedSubtitleCatUrl("https://www.subtitlecat.com/subs/1/a.srt"));
    }

    [Fact]
    public void AutomationSchedulerCore_IncludesSubtitleAutoSyncPlan()
    {
        var plan = AutomationSchedulerCore.FindBuiltIn(AutomationSchedulerCore.SubtitleAutoSyncPlanKey);
        var schedule = AutomationSchedulerCore.FindBuiltInSchedule(AutomationSchedulerCore.SubtitleAutoSyncPlanKey, "default");

        Assert.NotNull(plan);
        Assert.Equal("SubtitleSync", plan!.TaskType);
        Assert.NotNull(schedule);
        Assert.Equal(new TimeOnly(2, 10), schedule!.RunAt);
    }

    [Fact]
    public void RuntimeLogService_AlwaysOnDetailedMode_AndRecordsSlowOr4xxApiDiagnostics()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-runtimelog-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try {
            string dbPath = Path.Combine(tempDir, "missing.db");
            var perf = new PerformanceDiagnosticsService(tempDir, dbPath);
            var svc = new RuntimeLogService(tempDir, dbPath, perf);
            Assert.True(svc.IsVerbose);
            Assert.Equal("verbose", svc.Status().Mode);

            svc.RecordApiDiagnostic("PUT", "/api/settings/all", 400, 120);
            svc.RecordApiDiagnostic("GET", "/api/media", 200, 4200);
            Assert.True(svc.Status().TotalBytes > 0);
        } finally {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void VideoSubtitleService_CleanSubtitleMojibake_FixesDoubleEncodedSymbolsAndPositionsCue()
    {
        Assert.Equal("现在不行.. ♥ ♪ …", VideoSubtitleService.CleanSubtitleMojibake("现在不行.. â¥ âª â¦"));
        string vtt = VideoSubtitleService.ConvertToWebVtt("1\n00:00:01,000 --> 00:00:03,000\n现在不行.. â¥\n", ".srt", 0);
        Assert.Contains("00:00:01.000 --> 00:00:03.000 line:92% align:center", vtt);
        Assert.Contains("现在不行.. ♥", vtt);
    }

    [Fact]
    public void SubtitleCat_LanguagePreferenceAndHardcodedSkipRules_WorkCorrectly()
    {
        Assert.True(SubtitleCatSyncService.HasHardcodedSubtitleIndicator("SSIS-286-C.mp4"));
        Assert.True(SubtitleCatSyncService.HasHardcodedSubtitleIndicator("ABP-123_中字.mkv"));
        Assert.False(SubtitleCatSyncService.HasHardcodedSubtitleIndicator("SSIS-286.mp4"));

        string html = """
            <a id="download_zh-TW" href="/subs/12/SSIS-286-zh-TW.srt">TW</a>
            <a id="download_ja" href="/subs/12/SSIS-286-ja.srt">JA</a>
            """;
        var tw = SubtitleCatSyncService.ParseDetailLanguageLinksHtml(html, "https://www.subtitlecat.com/subs/12/SSIS-286.html", "SSIS-286", "SSIS-286", "zh-TW");
        Assert.Single(tw);
        Assert.Equal("繁体中文", tw[0].Language);
        Assert.Contains("zh-TW.srt", tw[0].DownloadUrl);
    }

    [Fact]
    public void MovieNumberExtractor_DoesNotMisidentifyVolSuffixAsCode()
    {
        string? rulesPath = null;
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent) {
            string p = Path.Combine(d.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(p)) { rulesPath = p; break; }
        }
        Assert.NotNull(rulesPath);
        var extractor = new MovieNumberExtractor(rulesPath!);
        var res = extractor.Extract("120713-495 某标题 Vol.18.mp4");
        Assert.Equal("120713-495", res.NormalizedNumber);
    }

    [Fact]
    public async Task LooseComplexNamedSubtitles_Issue21Samples_MoveIntoManagedStorage()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"lmm-issue21-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(tempRoot);
            string dbPath = Path.Combine(tempRoot, "data", "LocalMediaManager.db");
            string libRoot = Path.Combine(tempRoot, "Lib");
            string movieDir1 = Path.Combine(libRoot, "StudioA", "STARS-804");
            string movieDir2 = Path.Combine(libRoot, "StudioB", "SGKI-108");
            string movieDir3 = Path.Combine(libRoot, "StudioA", "STARS-703");
            string imageRoot = Path.Combine(tempRoot, "MediaStorage");
            Directory.CreateDirectory(movieDir1);
            Directory.CreateDirectory(movieDir2);
            Directory.CreateDirectory(movieDir3);
            Directory.CreateDirectory(imageRoot);

            byte[] v1 = new byte[4096]; v1[0] = 1;
            byte[] v2 = new byte[4096]; v2[0] = 2;
            byte[] v3 = new byte[4096]; v3[0] = 3;
            await File.WriteAllBytesAsync(Path.Combine(movieDir1, "STARS-804.mp4"), v1);
            await File.WriteAllBytesAsync(Path.Combine(movieDir2, "SGKI-108.mp4"), v2);
            await File.WriteAllBytesAsync(Path.Combine(movieDir3, "STARS-703.mp4"), v3);

            // Drop all 3 exact Issue #21 loose filenames right into library root
            string sub1 = Path.Combine(libRoot, "Rei Kamiki - STARS-804-CN-zh-CN.srt");
            string sub2 = Path.Combine(libRoot, "SGKI-108.zh-cn(by transub)-zh-CN.srt");
            string sub3 = Path.Combine(libRoot, "STARS-703-DS-zh-CN.srt");
            await File.WriteAllTextAsync(sub1, "1\n00:00:01,000 --> 00:00:03,000\nSTARS-804\n");
            await File.WriteAllTextAsync(sub2, "1\n00:00:01,000 --> 00:00:03,000\nSGKI-108\n");
            await File.WriteAllTextAsync(sub3, "1\n00:00:01,000 --> 00:00:03,000\nSTARS-703\n");

            string? rulesPath = null;
            for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent) {
                string p = Path.Combine(d.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
                if (File.Exists(p)) { rulesPath = p; break; }
            }
            var mediaStorage = new MediaStoragePathResolver(dbPath, tempRoot);
            var locator = new FfmpegLocator(dbPath, tempRoot, searchEnvironmentPath: false);
            var ffmpegSettings = new FfmpegPluginSettingsService(dbPath, locator);
            var tickets = new ResourceAccessTicketService();
            var coordinator = new SettingsSaveCoordinator(dbPath, tempRoot, Path.Combine(tempRoot, "legacy.db"),
                new MetadataProviderSettingsService(dbPath), new NfoService(dbPath, mediaStorage),
                new PlaybackSettingsService(dbPath, Path.Combine(tempRoot, "legacy.db")));
            var cur = await coordinator.ReadAsync();
            await coordinator.SaveAsync(cur with {
                Scan = new ScanSettingsDto(0),
                MediaStorage = cur.MediaStorage with { RootPath = imageRoot },
                Playback = cur.Playback with { AutoPlayNext = true },
            });
            // Also verify #20 AutoPlayNext persists as true
            Assert.True((await coordinator.ReadAsync()).Playback.AutoPlayNext);

            var subService = new VideoSubtitleService(dbPath, locator, ffmpegSettings, tickets, mediaStorage);
            var libService = new LibraryWorkflowService(dbPath, new MovieNumberExtractor(rulesPath!), subtitleService: subService);
            var lib = await libService.CreateLibraryAsync(new("Issue21Lib", null, true, [new(libRoot)], nameof(LibraryType.Standard), MoveExternalSubtitlesToStorage: true));
            var scan = await libService.StartScanAsync(lib.Id, new(FullScan: true, AutoSync: false));
            Assert.True(await libService.RunQueuedScanForTestsAsync(scan.TaskId));

            Assert.False(File.Exists(sub1));
            Assert.False(File.Exists(sub2));
            Assert.False(File.Exists(sub3));
            Assert.True(Directory.GetFiles(Path.Combine(imageRoot, "STARS-804"), "*.srt").Length == 1);
            Assert.True(Directory.GetFiles(Path.Combine(imageRoot, "SGKI-108"), "*.srt").Length == 1);
            Assert.True(Directory.GetFiles(Path.Combine(imageRoot, "STARS-703"), "*.srt").Length == 1);
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempRoot, true); } catch { }
        }
    }

    [Fact]
    public void SuspiciousRecursiveSubdir_BlocksMountLoopAndDeepNesting()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-loop-root");
        Assert.False(LibraryWorkflowService.IsSuspiciousRecursiveSubdir(root, root, "115"));
        Assert.False(LibraryWorkflowService.IsSuspiciousRecursiveSubdir(root, Path.Combine(root, "115"), "115"));
        Assert.False(LibraryWorkflowService.IsSuspiciousRecursiveSubdir(root, Path.Combine(root, "115", "115"), "115"));
        Assert.True(LibraryWorkflowService.IsSuspiciousRecursiveSubdir(root, Path.Combine(root, "115", "115", "115"), "115"));
    }

    [Fact]
    public void ShortKanaBucketName_BlocksPseudonymsAndAllowsNormalActresses()
    {
        Assert.True(ActorCatalogService.IsShortKanaNoProfileBucketName("もみじ"));
        Assert.True(ActorCatalogService.IsShortKanaNoProfileBucketName("アイ"));
        Assert.True(ActorCatalogService.IsShortKanaNoProfileBucketName("なの"));
        Assert.True(ActorCatalogService.IsShortKanaNoProfileBucketName("ムラタ"));
        Assert.False(ActorCatalogService.IsShortKanaNoProfileBucketName("三上悠亜"));
        Assert.False(ActorCatalogService.IsShortKanaNoProfileBucketName("明日花キララ"));
        Assert.False(ActorCatalogService.IsShortKanaNoProfileBucketName("miru"));
        Assert.False(ActorCatalogService.IsShortKanaNoProfileBucketName("似鳥"));
    }

    [Fact]
    public void SubtitleCatNetworkError_FormatsTlsInnerException()
    {
        var inner = new System.Security.Authentication.AuthenticationException("Authentication failed because the remote party sent a TLS alert: 'HandshakeFailure'.");
        var outer = new HttpRequestException("The SSL connection could not be established, see inner exception.", inner);
        Assert.True(SubtitleCatSyncService.IsTransientNetworkError(outer, CancellationToken.None));
        string formatted = SubtitleCatSyncService.FormatFriendlyNetworkError(outer);
        Assert.Contains("TLS 握手失败", formatted);
        Assert.Contains("HandshakeFailure", formatted);
    }

    [Fact]
    public async Task PlaybackSettings_PersistsAndClampsSubtitleFontSize()
    {
        string root = Path.Combine(Path.GetTempPath(), $"lmm-v5-subsize-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string dbPath = Path.Combine(root, "lmm.db");
        try {
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE AppSettings(Key TEXT PRIMARY KEY, ValueJson TEXT NOT NULL, ValueType TEXT NOT NULL, UpdatedAt TEXT NOT NULL);";
                await cmd.ExecuteNonQueryAsync();
            }
            var service = new PlaybackSettingsService(dbPath, Path.Combine(root, "missing-legacy.sqlite"));
            PlaybackSettingsDto initial = await service.ReadAsync();
            Assert.Equal(40, initial.SubtitleFontSize);

            PlaybackSettingsDto saved = await service.SavePreferencesAsync(initial with { SubtitleFontSize = 42 });
            Assert.Equal(42, saved.SubtitleFontSize);
            Assert.Equal(42, (await service.ReadAsync()).SubtitleFontSize);

            PlaybackSettingsDto clamped = await service.SavePreferencesAsync(initial with { SubtitleFontSize = 999 });
            Assert.Equal(56, clamped.SubtitleFontSize);
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public void UncodedMovie_NfoUsesVideoStemOrTitleInsteadOfMovieId()
    {
        var resolver = new MediaStoragePathResolver("dummy.db", Path.GetTempPath());
        var settings = new MediaStorageSettingsDto(Path.Combine(Path.GetTempPath(), "lmm-storage"), "Posters", "Thumbnails", "Fanart", "Previews", "Screenshots", "WallCrops", "GIF", "NFO", "{code}", "{code}");
        var movie = new MediaStorageMovie(123, "", "My Holiday Clip");
        MediaStorageResourcePath resolved = resolver.ResolveForMovie(settings, movie, "NFO", ".nfo");
        Assert.Equal("My Holiday Clip.nfo", resolved.FileName);
        Assert.DoesNotContain("MOVIE-123.nfo", resolved.FileName, StringComparison.OrdinalIgnoreCase);

        var ctx = new MovieStorageContext(movie, "per_movie_folder", Path.Combine(Path.GetTempPath(), "shared", "Trip_2026.mp4"), null, "Trip_2026", null, 1);
        MediaStorageResourcePath loose = resolver.ResolveForMovie(settings, ctx, "NFO", ".nfo");
        Assert.Equal("Trip_2026.nfo", loose.FileName);
    }

    [Fact]
    public async Task FolderLibrary_AllowsAutoImportLocalSidecar()
    {
        string root = Path.Combine(Path.GetTempPath(), $"lmm-v5-folder-sidecar-{Guid.NewGuid():N}");
        string mediaDir = Path.Combine(root, "media");
        Directory.CreateDirectory(mediaDir);
        string dbPath = Path.Combine(root, "lmm.db");
        try {
            await ApplyBaselineMigrationsAsync(dbPath);
            var workflow = new LibraryWorkflowService(dbPath);
            LibraryMutationResult created = await workflow.CreateLibraryAsync(new LibraryCommand(
                "文件夹合集",
                null,
                true,
                [new LibraryFolderCommand(mediaDir, true, true)],
                "Folder",
                "LocalStorage",
                AutoImportLocalSidecar: true));
            Assert.True(created.Id > 0);
            IReadOnlyList<LibraryDto> libraries = await ProductReader.ReadLibrariesAsync(dbPath);
            LibraryDto lib = Assert.Single(libraries, item => item.Id == created.Id);
            Assert.Equal("Folder", lib.LibraryType);
            Assert.True(lib.AutoImportLocalSidecar);
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    [Fact]
    public async Task DeleteProtection_CannotBeDismissedAndCanBeAbandoned()
    {
        string root = Path.Combine(Path.GetTempPath(), $"lmm-v5-issue28-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string dbPath = Path.Combine(root, "lmm.db");
        try {
            await ApplyBaselineMigrationsAsync(dbPath);
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO Movies(Id, Code, Title, CreatedAt, UpdatedAt) VALUES(10, 'WANZ-626', 'WANZ-626', '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                    INSERT INTO Tasks(Id, TaskType, Status, Stage, Progress, TotalItems, CompletedItems, ErrorMessage, CreatedAt, UpdatedAt)
                    VALUES(6384, 'DeleteMedia', 'Failed', 'Failed', 0, 1, 0, 'write protected', '2026-12-20T00:00:00Z', '2026-12-20T00:00:00Z');
                    INSERT INTO DeleteProtections(ProtectionKey, TaskId, MovieId, PlanJson, BackupPath, CreatedAt) VALUES('pk-6384-10', 6384, 10, '{}', '', '2026-12-20T00:00:00Z');
                    INSERT INTO DeleteProtectedPaths(Path, ProtectionKey) VALUES('I:\WANZ-626.mp4', 'pk-6384-10');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var taskService = new TaskCommandService(dbPath, null!, null!, null!, null!, null!, null!, null!);
            InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => taskService.DeleteAsync(6384));
            Assert.Contains("删除保护锁", ex.Message);

            var logs = new TaskLogService(dbPath);
            var safeDelete = new SafeDeleteWorkflowService(dbPath, new ProductWriter(dbPath), logs);
            TaskMutationResult abandoned = await safeDelete.AbandonProtectionAsync(6384);
            Assert.Equal("Cancelled", abandoned.Status);
            Assert.Contains("解除", abandoned.Message);

            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM DeleteProtections WHERE TaskId=6384";
                Assert.Equal(0L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
                cmd.CommandText = "SELECT COUNT(*) FROM DeleteProtectedPaths WHERE ProtectionKey='pk-6384-10'";
                Assert.Equal(0L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
            }
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }

    private static async Task ApplyBaselineMigrationsAsync(string dbPath)
    {
        string migrationDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LocalMediaManager.Migration", "migrations"));
        await using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
        await conn.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0015_LibraryTypesAndLocalMedia.sql", "0019_LibrarySourceAvailability.sql", "0026_DeleteProtection.sql",
            "0027_TaskHistoryDismissals.sql", "0031_MediaFilePartsAndFolderPaths.sql", "0043_CloudLibrariesAndConnections.sql",
            "0047_CloudScanSchedule.sql"
        }) {
            string path = Path.Combine(migrationDir, file);
            if (!File.Exists(path)) continue;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = await File.ReadAllTextAsync(path);
            await cmd.ExecuteNonQueryAsync();
        }
    }

    [Fact]
    public async Task TagGovernance_UncategorizedNfo_GenreDeleteAntiResurrect_AndCrossMerge()
    {
        string root = Path.Combine(Path.GetTempPath(), $"lmm-v6-taggov-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string dbPath = Path.Combine(root, "lmm.db");
        try {
            await ApplyBaselineMigrationsAsync(dbPath);
            string migDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "LocalMediaManager.Migration", "migrations"));
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                foreach (string extra in new[] { "0010_DeletedMovieRatings.sql", "0012_MediaStorageSettings.sql" }) {
                    string p = Path.Combine(migDir, extra);
                    if (File.Exists(p)) {
                        await using var mc = conn.CreateCommand();
                        mc.CommandText = await File.ReadAllTextAsync(p);
                        try { await mc.ExecuteNonQueryAsync(); } catch { }
                    }
                }
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    ALTER TABLE Tags ADD COLUMN CategoryId INTEGER;
                    CREATE TABLE IF NOT EXISTS TagCategories(Id INTEGER PRIMARY KEY AUTOINCREMENT, Name TEXT NOT NULL, NormalizedName TEXT NOT NULL, SortOrder INTEGER NOT NULL DEFAULT 0, IsSystem INTEGER NOT NULL DEFAULT 0, CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL);
                    CREATE TABLE IF NOT EXISTS TagSortCache(TagId INTEGER PRIMARY KEY, MovieCount INTEGER NOT NULL, SortDate TEXT NOT NULL);
                    INSERT INTO TagCategories(Id, Name, NormalizedName, SortOrder, IsSystem, CreatedAt, UpdatedAt) VALUES(10, '身材特征', '身材特征', 1, 0, '2026-12-21T00:00:00Z', '2026-12-21T00:00:00Z');
                    INSERT INTO Movies(Id, Code, Title, CreatedAt, UpdatedAt) VALUES(1, 'ABC-001', 'ABC-001', '2026-12-21T00:00:00Z', '2026-12-21T00:00:00Z');
                    INSERT INTO Movies(Id, Code, Title, CreatedAt, UpdatedAt) VALUES(2, 'ABC-002', 'ABC-002', '2026-12-21T00:00:00Z', '2026-12-21T00:00:00Z');
                    INSERT INTO Genres(Id, Name, NormalizedName) VALUES(101, '巨乳', '巨乳');
                    INSERT INTO Genres(Id, Name, NormalizedName) VALUES(102, '无意义标签', '无意义标签');
                    INSERT INTO MovieGenres(MovieId, GenreId) VALUES(1, 101), (1, 102);
                    INSERT INTO Tags(Id, Name, NormalizedName, Source, CategoryId, CreatedAt, UpdatedAt) VALUES(201, '巨乳', '巨乳', 'NFO', NULL, '2026-12-21T00:00:00Z', '2026-12-21T00:00:00Z');
                    INSERT INTO MovieTags(MovieId, TagId, CreatedAt) VALUES(2, 201, '2026-12-21T00:00:00Z');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }

            var catalog = new TagCatalogService(dbPath);
            // 1. NFO uncategorized tag appears under virtual category Id=0
            IReadOnlyList<TagCategoryDto> groups = await catalog.ReadGroupsAsync();
            TagCategoryDto uncat = Assert.Single(groups, g => g.Id == TagCatalogService.UncategorizedCategoryId);
            Assert.Contains(uncat.Tags, t => t.Id == 201 && t.Name == "巨乳");

            // 2. Delete non-custom genre and verify anti-resurrect rule
            MutationResult delRes = await catalog.DeleteGenreAsync(102);
            Assert.True(delRes.Changed);
            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                TagGovernanceRules rules = await TagGovernanceStore.ReadRulesAsync(conn);
                var resolved = TagGovernanceStore.ResolveIncoming(rules, "genre", "无意义标签");
                Assert.Equal("skip", resolved.Action);
            }

            // 3. Cross-merge Genre 101 ('巨乳') + NFO Tag 201 ('巨乳') into custom Tag under Category 10 ('身材特征')
            TagCrossMergeResult merged = await catalog.CrossMergeAsync(new TagCrossMergeCommand(
                [new TagMergeSourceRef("genre", 101), new TagMergeSourceRef("tag", 201)],
                "tag",
                "巨乳",
                10));
            Assert.True(merged.Changed);
            Assert.Equal("tag", merged.TargetKind);
            Assert.Equal(2, merged.MovieCount);

            await using (var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                TagGovernanceRules rules = await TagGovernanceStore.ReadRulesAsync(conn);
                var redirected = TagGovernanceStore.ResolveIncoming(rules, "genre", "巨乳");
                Assert.Equal("tag", redirected.Action);
                Assert.Equal("巨乳", redirected.Name);
                Assert.Equal(10L, redirected.CategoryId);
            }
        } finally {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { Directory.Delete(root, true); } catch { }
        }
    }
}

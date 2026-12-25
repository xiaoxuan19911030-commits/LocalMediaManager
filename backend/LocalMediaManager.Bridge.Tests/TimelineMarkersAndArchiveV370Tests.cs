using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class TimelineMarkersAndArchiveV370Tests : IDisposable
{
    private readonly string tempDir = Path.Combine(Path.GetTempPath(), "lmm-v370-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string dataRoot;
    private readonly string dbPath;
    private readonly string imageRoot;

    public TimelineMarkersAndArchiveV370Tests()
    {
        dataRoot = Path.Combine(tempDir, "dataRoot");
        dbPath = Path.Combine(dataRoot, "data", "LocalMediaManager.db");
        imageRoot = Path.Combine(tempDir, "MediaStorage");
        Directory.CreateDirectory(imageRoot);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { }
    }

    private async Task InitializeDbAsync()
    {
        await DatabaseUpgradeRunner.InitializeFreshAsync(dataRoot);
    }

    private async Task<SqliteConnection> OpenWriteAsync()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await conn.OpenAsync();
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON;";
        await pragma.ExecuteNonQueryAsync();
        return conn;
    }

    private static byte[] CreateValidPng()
    {
        using var bmp = new SKBitmap(32, 32);
        using (var canvas = new SKCanvas(bmp)) canvas.Clear(SKColors.SteelBlue);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    [Fact]
    public async Task Migration0050CreatesCaptureSecondsAndTimelineMarkers()
    {
        await InitializeDbAsync();
        await using var conn = await OpenWriteAsync();

        await using var verCmd = conn.CreateCommand();
        verCmd.CommandText = "SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'";
        Assert.Equal("51", Convert.ToString(await verCmd.ExecuteScalarAsync()));

        Assert.True(await SqlitePriority.ColumnExistsAsync(conn, "Images", "CaptureSeconds"));
        Assert.True(await SqlitePriority.TableExistsAsync(conn, "MovieTimelineMarkers"));
        Assert.True(await SqlitePriority.TableExistsAsync(conn, "DeletedMovieHistory"));

        await using var fkCmd = conn.CreateCommand();
        fkCmd.CommandText = "PRAGMA foreign_key_check";
        await using var r = await fkCmd.ExecuteReaderAsync();
        Assert.False(await r.ReadAsync());
    }

    [Fact]
    public async Task TimelineMarkerCrudAndCascadeDeleteWork()
    {
        await InitializeDbAsync();
        long movieId;
        await using (var conn = await OpenWriteAsync())
        {
            string now = DateTimeOffset.UtcNow.ToString("O");
            await using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO Movies(Code,Title,CreatedAt,UpdatedAt) VALUES('TIM-001','Timeline Test',$at,$at); SELECT last_insert_rowid();";
            ins.Parameters.AddWithValue("$at", now);
            movieId = Convert.ToInt64(await ins.ExecuteScalarAsync());
        }

        var service = new MovieTimelineMarkerService(dbPath);
        MovieTimelineMarkerDto m2 = await service.CreateAsync(movieId, new(305.25, "精彩片段", null, "amber"));
        MovieTimelineMarkerDto m1 = await service.CreateAsync(movieId, new(42.0, "片头", null, "primary"));

        IReadOnlyList<MovieTimelineMarkerDto> list = await service.ListAsync(movieId);
        Assert.Equal(2, list.Count);
        Assert.Equal(m1.Id, list[0].Id);
        Assert.Equal(m2.Id, list[1].Id);
        Assert.Equal(305.25, list[1].PositionSeconds);

        MovieTimelineMarkerDto updated = await service.UpdateAsync(movieId, m2.Id, new(Label: "高能名场面", Color: "rose"));
        Assert.Equal("高能名场面", updated.Label);
        Assert.Equal("rose", updated.Color);

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(movieId, new(-1, "bad")));
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(movieId, new(10, "   ")));

        Assert.True(await service.DeleteAsync(movieId, m1.Id));
        Assert.Single(await service.ListAsync(movieId));

        // Verify cascade delete when Movie is deleted
        await using (var conn = await OpenWriteAsync())
        {
            await using var del = conn.CreateCommand();
            del.CommandText = "DELETE FROM Movies WHERE Id=$id";
            del.Parameters.AddWithValue("$id", movieId);
            await del.ExecuteNonQueryAsync();
        }
        Assert.Empty(await service.ListAsync(movieId));
    }

    [Fact]
    public async Task UploadedScreenshotPersistsCaptureSecondsAndParsesLegacyNameFallback()
    {
        await InitializeDbAsync();
        long movieId;
        await using (var conn = await OpenWriteAsync())
        {
            string now = DateTimeOffset.UtcNow.ToString("O");
            await using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO Movies(Code,Title,CreatedAt,UpdatedAt) VALUES('CAP-001','Capture Test',$at,$at); SELECT last_insert_rowid();";
            ins.Parameters.AddWithValue("$at", now);
            movieId = Convert.ToInt64(await ins.ExecuteScalarAsync());
        }

        string pngPath = Path.Combine(tempDir, "shot.png");
        await File.WriteAllBytesAsync(pngPath, CreateValidPng());

        var resolver = new MediaStoragePathResolver(dbPath, tempDir, imageRoot);
        var workflow = new ImageWorkflowService(dbPath, imageRoot, resolver);
        await workflow.ReplaceAsync(movieId, "Screenshot", pngPath, CancellationToken.None, allowOverwriteLocked: true, captureSeconds: 184.5);

        var assetService = new ImageAssetService(dbPath, imageRoot, new CoverResolver(dbPath), new MainWriter());
        IReadOnlyList<ImageAssetDto> assets = await assetService.ReadMovieAssetsAsync(movieId, "http://127.0.0.1:47831");
        ImageAssetDto shot = Assert.Single(assets, a => a.Type == "Screenshot");
        Assert.Equal(184.5, shot.CaptureSeconds);

        Assert.Equal(318.0, ImageAssetService.TryParseCaptureSecondsFromPath("/cache/player-shot-42-318s.jpg"));
        Assert.Null(ImageAssetService.TryParseCaptureSecondsFromPath("/cache/poster.jpg"));
    }

    [Fact]
    public async Task AutoScreenshotAndCoverMasterSwitchBlocksAutomaticBackfillWhenOff()
    {
        await InitializeDbAsync();
        var metadata = new MetadataProviderSettingsService(dbPath);
        var nfo = new NfoService(dbPath, new MediaStoragePathResolver(dbPath, tempDir, imageRoot));
        var playback = new PlaybackSettingsService(dbPath, Path.Combine(tempDir, "legacy.sqlite"));
        var coordinator = new SettingsSaveCoordinator(dbPath, tempDir, Path.Combine(tempDir, "legacy.sqlite"), metadata, nfo, playback, imageRoot);

        UnifiedSettingsDto initial = await coordinator.ReadAsync();
        Assert.True(initial.Scan.AutoScreenshotAndCoverEnabled);
        Assert.True(await SettingsSaveCoordinator.ReadAutoScreenshotAndCoverEnabledAsync(dbPath));

        UnifiedSettingsDto updated = initial with
        {
            Scan = initial.Scan with { AutoScreenshotAndCoverEnabled = false },
            MediaStorage = initial.MediaStorage with { ArchiveActorFolderEnabled = true },
        };
        await coordinator.SaveAsync(updated, createMissingMediaStorageRoot: true);

        UnifiedSettingsDto reloaded = await coordinator.ReadAsync();
        Assert.False(reloaded.Scan.AutoScreenshotAndCoverEnabled);
        Assert.True(reloaded.MediaStorage.ArchiveActorFolderEnabled);
        Assert.Equal("skip", reloaded.MediaStorage.ArchiveMultiActorPolicy);
        Assert.False(await SettingsSaveCoordinator.ReadAutoScreenshotAndCoverEnabledAsync(dbPath));

        var genCoverSvc = new GeneratedCoverTaskService(
            dbPath, imageRoot, new CoverResolver(dbPath), new GeneratedCoverSettingsService(dbPath),
            new FfmpegLocator(dbPath, tempDir), new TaskLogService(dbPath), new NoopFaceDetector());
        Assert.Equal(0, await genCoverSvc.EnqueueEligibleAsync());
    }

    [Fact]
    public async Task ArchiveActorFolderUsesCanonicalNameForSingleActorAndSkipsMultiAndZeroActor()
    {
        await InitializeDbAsync();
        string libRoot = Path.Combine(tempDir, "Library");
        Directory.CreateDirectory(libRoot);

        string vidSingle = Path.Combine(libRoot, "ACT-001.mp4");
        string vidMulti = Path.Combine(libRoot, "ACT-002.mp4");
        string vidZero = Path.Combine(libRoot, "ACT-003.mp4");
        await File.WriteAllBytesAsync(vidSingle, new byte[64]);
        await File.WriteAllBytesAsync(vidMulti, new byte[64]);
        await File.WriteAllBytesAsync(vidZero, new byte[64]);

        long libId, mSingle, mMulti, mZero;
        await using (var conn = await OpenWriteAsync())
        {
            string now = DateTimeOffset.UtcNow.ToString("O");
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO Libraries(Name,LibraryType,IsEnabled,CreatedAt,UpdatedAt) VALUES('Std','Standard',1,$at,$at); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$at", now);
                libId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
            }
            await using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES($lib,$path,$norm,1,$at,$at)";
                cmd.Parameters.AddWithValue("$lib", libId);
                cmd.Parameters.AddWithValue("$path", libRoot);
                cmd.Parameters.AddWithValue("$norm", libRoot.ToLowerInvariant());
                cmd.Parameters.AddWithValue("$at", now);
                await cmd.ExecuteNonQueryAsync();
            }

            async Task<long> AddMovie(string code, string filePath)
            {
                await using var mc = conn.CreateCommand();
                mc.CommandText = "INSERT INTO Movies(Code,Title,CreatedAt,UpdatedAt) VALUES($c,$c,$at,$at); SELECT last_insert_rowid();";
                mc.Parameters.AddWithValue("$c", code);
                mc.Parameters.AddWithValue("$at", now);
                long mId = Convert.ToInt64(await mc.ExecuteScalarAsync());
                await using var fc = conn.CreateCommand();
                fc.CommandText = "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,MediaType,IsPrimary,ExistsState,FileSize,CreatedAt,UpdatedAt) VALUES($m,$lib,$p,$p,$fn,'.mp4','Video',1,'Present',64,$at,$at)";
                fc.Parameters.AddWithValue("$m", mId);
                fc.Parameters.AddWithValue("$lib", libId);
                fc.Parameters.AddWithValue("$p", filePath);
                fc.Parameters.AddWithValue("$fn", Path.GetFileName(filePath));
                fc.Parameters.AddWithValue("$at", now);
                await fc.ExecuteNonQueryAsync();
                return mId;
            }

            mSingle = await AddMovie("ACT-001", vidSingle);
            mMulti = await AddMovie("ACT-002", vidMulti);
            mZero = await AddMovie("ACT-003", vidZero);

            long a1, a2;
            await using (var ac = conn.CreateCommand())
            {
                ac.CommandText = "INSERT INTO Actors(Name,NormalizedName,CreatedAt,UpdatedAt) VALUES('河北彩伽','河北彩伽',$at,$at); SELECT last_insert_rowid();";
                ac.Parameters.AddWithValue("$at", now);
                a1 = Convert.ToInt64(await ac.ExecuteScalarAsync());
            }
            await using (var ac = conn.CreateCommand())
            {
                ac.CommandText = "INSERT INTO Actors(Name,NormalizedName,CreatedAt,UpdatedAt) VALUES('三上悠亚','三上悠亚',$at,$at); SELECT last_insert_rowid();";
                ac.Parameters.AddWithValue("$at", now);
                a2 = Convert.ToInt64(await ac.ExecuteScalarAsync());
            }
            await using (var lk = conn.CreateCommand())
            {
                lk.CommandText = "INSERT INTO MovieActors(MovieId,ActorId) VALUES($m1,$a1),($m2,$a1),($m2,$a2)";
                lk.Parameters.AddWithValue("$m1", mSingle);
                lk.Parameters.AddWithValue("$m2", mMulti);
                lk.Parameters.AddWithValue("$a1", a1);
                lk.Parameters.AddWithValue("$a2", a2);
                await lk.ExecuteNonQueryAsync();
            }
        }

        // Enable per-library ArchiveActorFolderEnabled via LibraryArchiveActorFolderStore
        await using (var conn = await OpenWriteAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            await LibraryStorageLayoutStore.SetOverrideAsync(conn, tx, libId, "per_movie_folder");
            await LibraryArchiveActorFolderStore.SetEnabledAsync(conn, tx, libId, true);
            await tx.CommitAsync();
        }
        var resolver = new MediaStoragePathResolver(dbPath, tempDir, imageRoot);

        var migrationSvc = new StorageLayoutMigrationService(dbPath, resolver, new TaskLogService(dbPath));
        StorageLayoutMigrationPreviewDto preview = await migrationSvc.PreviewAsync(
            new StorageLayoutMigrationPreviewCommand(libId, "per_movie_folder", IncludeVideos: true));

        StorageLayoutMigrationItemPreviewDto singleItem = Assert.Single(preview.Items, i => i.MovieId == mSingle);
        StorageLayoutMigrationItemPreviewDto multiItem = Assert.Single(preview.Items, i => i.MovieId == mMulti);
        StorageLayoutMigrationItemPreviewDto zeroItem = Assert.Single(preview.Items, i => i.MovieId == mZero);

        Assert.Contains(singleItem.SampleMoves, s => s.Contains("河北彩伽/ACT-001/ACT-001.mp4", StringComparison.Ordinal));
        Assert.Contains(multiItem.SampleMoves, s => s.Contains("→ ACT-002/ACT-002.mp4", StringComparison.Ordinal));
        Assert.Contains(zeroItem.SampleMoves, s => s.Contains("→ ACT-003/ACT-003.mp4", StringComparison.Ordinal));

        // Disabling per-library toggle immediately reverts single-actor movie to flat layout
        await using (var conn = await OpenWriteAsync())
        {
            await using var tx = await conn.BeginTransactionAsync();
            await LibraryArchiveActorFolderStore.SetEnabledAsync(conn, tx, libId, false);
            await tx.CommitAsync();
        }
        StorageLayoutMigrationPreviewDto flatPreview = await migrationSvc.PreviewAsync(
            new StorageLayoutMigrationPreviewCommand(libId, "per_movie_folder", IncludeVideos: true));
        StorageLayoutMigrationItemPreviewDto flatSingle = Assert.Single(flatPreview.Items, i => i.MovieId == mSingle);
        Assert.Contains(flatSingle.SampleMoves, s => s.Contains("→ ACT-001/ACT-001.mp4", StringComparison.Ordinal));

        Assert.Equal("_CON", StorageLayoutMigrationService.SafeActorSegment("CON"));
        Assert.Null(StorageLayoutMigrationService.SafeActorSegment("   "));
        Assert.Null(StorageLayoutMigrationService.SafeActorSegment(".."));
    }

    [Fact]
    public async Task AnimatedImageFormatSettingPersistsAndNormalizes()
    {
        await InitializeDbAsync();
        var svc = new FfmpegPluginSettingsService(dbPath);
        FfmpegPluginSettingsDto initial = await svc.ReadAsync();
        Assert.Equal("gif", initial.AnimatedImageFormat);

        FfmpegPluginSettingsDto saved = await svc.SaveAsync(initial with { AnimatedImageFormat = "WEBP" });
        Assert.Equal("webp", saved.AnimatedImageFormat);
        Assert.Equal("webp", (await svc.ReadAsync()).AnimatedImageFormat);

        FfmpegPluginSettingsDto invalid = await svc.SaveAsync(initial with { AnimatedImageFormat = "mp4" });
        Assert.Equal("gif", invalid.AnimatedImageFormat);
    }

    [Fact]
    public void ActorNameSanitizerFlagsCourseAndChanDescriptionsWithoutHurtingRealNames()
    {
        Assert.True(ActorNameSanitizer.IsAmateurPersonaName("マイちゃん 新規 120分コース"));
        Assert.True(ActorNameSanitizer.IsAmateurPersonaName("ゆいちゃん 90分コース"));
        Assert.True(ActorNameSanitizer.IsAmateurPersonaName("ももちゃん 体験コース"));
        Assert.False(ActorNameSanitizer.IsAmateurPersonaName("小谷アリサ"));
        Assert.False(ActorNameSanitizer.IsAmateurPersonaName("河北彩伽"));
        Assert.False(ActorNameSanitizer.IsAmateurPersonaName("三上悠亜"));
    }

    [Fact]
    public async Task TagDuplicatePreviewAndApplyMergesExactScriptAndSynonymGroupsSafely()
    {
        await InitializeDbAsync();
        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = await OpenWriteAsync())
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES
                  (1,'TAG-001','Movie 1',$at,$at),
                  (2,'TAG-002','Movie 2',$at,$at),
                  (3,'TAG-003','Movie 3',$at,$at);
                INSERT INTO Genres(Id,Name,NormalizedName) VALUES
                  (10,'字幕','字幕'),
                  (11,'単体作品','単体作品'),
                  (12,'單體作品','單體作品'),
                  (13,'中出し','中出し'),
                  (14,'中出','中出'),
                  (15,'独占配信','独占配信');
                INSERT OR IGNORE INTO TagCategories(Id,Name,NormalizedName,IsSystem,SortOrder,CreatedAt,UpdatedAt) VALUES
                  (101,'评分系统','评分系统',1,1,$at,$at),
                  (102,'常规分类','常规分类',0,2,$at,$at);
                INSERT OR IGNORE INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES
                  (20,'字幕','字幕','User',102,$at,$at),
                  (21,'五星','五星','User',101,$at,$at),
                  (22,'潮吹き','潮吹き','NFO',NULL,$at,$at),
                  (23,'潮吹','潮吹','NFO',NULL,$at,$at);
                INSERT INTO MovieGenres(MovieId,GenreId) VALUES (1,10),(2,10),(3,10),(1,11),(2,12),(1,13),(2,14),(1,15);
                INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES (2,20,$at),(1,22,$at),(2,23,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        var catalog = new TagCatalogService(dbPath);
        // Default: cross_source excludes custom tags (only compares synced genres vs NFO tags)
        TagDuplicatePreviewDto defaultPreview = await catalog.PreviewDuplicateTagsAsync();
        Assert.DoesNotContain(defaultPreview.Groups, g => g.Scope == "cross_source");

        // With includeCustomTagsInCrossSource=true: cross_source includes custom_tag and protects it as default target
        TagDuplicatePreviewDto preview = await catalog.PreviewDuplicateTagsAsync(CancellationToken.None, includeCustomTagsInCrossSource: true);
        // Tab 1 (synced): 単体作品/單體作品 + 中出し/中出
        TagDuplicateGroupDto[] syncedGroups = preview.Groups.Where(g => g.Scope == "synced").ToArray();
        Assert.Equal(2, syncedGroups.Length);
        Assert.All(syncedGroups, g => {
            Assert.True(g.DefaultSelected);
            Assert.All(g.Items, i => Assert.Equal("genre", i.SourceKind));
        });

        // Tab 2 (nfo): 潮吹き/潮吹 (uncategorized NFO tags only)
        TagDuplicateGroupDto nfoGroup = Assert.Single(preview.Groups, g => g.Scope == "nfo");
        Assert.True(nfoGroup.DefaultSelected);
        Assert.Equal("潮吹", nfoGroup.SuggestedTargetName);
        Assert.Null(nfoGroup.SuggestedTargetCategoryId);
        Assert.All(nfoGroup.Items, i => Assert.Equal("nfo_tag", i.SourceKind));

        // Tab 3 (cross_source): 字幕 (genre has 3 movies vs custom_tag has 1 movie -> MUST still default to custom_tag and DefaultSelected=false!)
        TagDuplicateGroupDto crossGroup = Assert.Single(preview.Groups, g => g.Scope == "cross_source");
        Assert.False(crossGroup.DefaultSelected);
        Assert.Equal("exact_cross_type", crossGroup.Reason);
        Assert.Equal("tag", crossGroup.SuggestedTargetKind);
        Assert.Equal(20, crossGroup.SuggestedTargetId);
        Assert.Equal(102, crossGroup.SuggestedTargetCategoryId);

        // System rating tag must never appear in duplicates
        Assert.DoesNotContain(preview.Groups.SelectMany(g => g.Items), i => i.Name == "五星");

        // Apply all 4 groups
        TagDuplicateApplyResult applied = await catalog.ApplyDuplicateTagsAsync(new TagDuplicateApplyCommand(
            preview.Groups.Select(g => new TagDuplicateApplyGroupCommand(
                g.Items.Select(i => new TagMergeSourceRef(i.Kind, i.Id)).ToArray(),
                g.SuggestedTargetKind,
                g.SuggestedTargetName,
                g.SuggestedTargetCategoryId)).ToArray()));

        Assert.Equal(4, applied.MergedGroups);
        Assert.Equal(0, applied.FailedGroups);

        // Re-scanning duplicates must now be 0
        TagDuplicatePreviewDto after = await catalog.PreviewDuplicateTagsAsync();
        Assert.Equal(0, after.TotalGroups);
    }

    [Fact]
    public async Task AnimatedWebpCaptureGeneratesValidAnimatedWebpFromMultiFrameMp4()
    {
        await InitializeDbAsync();
        var locator = new FfmpegLocator(dbPath, tempDir);
        var pluginSettings = new FfmpegPluginSettingsService(dbPath);
        FfmpegLookupResult detected = locator.Locate();
        if (!detected.Found || string.IsNullOrWhiteSpace(detected.Path)) return;
        string ffmpeg = detected.Path!;

        string videoPath = Path.Combine(tempDir, "sample_anim.mp4");
        using (var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo {
            FileName = ffmpeg,
            Arguments = $"-hide_banner -loglevel error -y -f lavfi -i testsrc=duration=3:size=640x360:rate=24 -c:v libx264 -pix_fmt yuv420p \"{videoPath}\"",
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!) {
            await proc.WaitForExitAsync();
            Assert.Equal(0, proc.ExitCode);
        }

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = await OpenWriteAsync()) {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,SourceType,IsEnabled,CreatedAt,UpdatedAt) VALUES (1,'Main','Standard','LocalStorage',1,$at,$at);
                INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES (1,'WEBP-001','WebP Test',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,MediaType,FileSize,IsPrimary,CreatedAt,UpdatedAt)
                VALUES (1,1,1,$path,lower($path),'sample_anim.mp4','.mp4','Video',1024,1,$at,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$path", videoPath);
            await cmd.ExecuteNonQueryAsync();
        }

        var pathResolver = new MediaStoragePathResolver(dbPath, tempDir, imageRoot);
        var images = new ImageWorkflowService(dbPath, imageRoot, pathResolver: pathResolver);
        var logs = new TaskLogService(dbPath);
        var generator = new ImageGenerationTaskService(dbPath, pathResolver, images, logs, locator, pluginSettings, new NoopPersonDetector(), new NoopFaceDetector());

        ImageMutationResult res = await generator.CaptureGifClipAsync(1, 0.5, 2.0, CancellationToken.None, formatOverride: "webp");
        Assert.True(res.Changed);

        string? savedPath = null;
        double? savedCapture = null;
        await using (var conn = await OpenWriteAsync()) {
            await using var q = conn.CreateCommand();
            q.CommandText = "SELECT FilePath, CaptureSeconds FROM Images WHERE MovieId=1 AND ImageType='GIF' ORDER BY Id DESC LIMIT 1";
            await using var r = await q.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            savedPath = r.GetString(0);
            savedCapture = r.IsDBNull(1) ? null : r.GetDouble(1);
        }
        Assert.NotNull(savedPath);
        Assert.EndsWith(".webp", savedPath!, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(savedPath!));
        Assert.Equal(0.5, savedCapture);
        byte[] bytes = await File.ReadAllBytesAsync(savedPath!);
        Assert.True(bytes.Length > 2048);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal("WEBP", System.Text.Encoding.ASCII.GetString(bytes, 8, 4));
        Assert.Contains("ANIM", System.Text.Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 256)));
    }

    [Fact]
    public async Task MetaTubeApiTokenPersistsPreservesClearsAndSendsBearerHeaderOnlyToMetaTubeOrigin()
    {
        await InitializeDbAsync();
        var providerSettings = new MetadataProviderSettingsService(dbPath);
        var pathResolver = new MediaStoragePathResolver(dbPath, tempDir, imageRoot);
        var nfo = new NfoService(dbPath, pathResolver);
        var playback = new PlaybackSettingsService(dbPath, Path.Combine(tempDir, "legacy.db"));
        var coordinator = new SettingsSaveCoordinator(dbPath, tempDir, Path.Combine(tempDir, "legacy.db"), providerSettings, nfo, playback, imageRoot);

        UnifiedSettingsDto initial = await coordinator.ReadAsync();
        Assert.Equal("", initial.MetaTube.ApiToken);

        // Save token
        UnifiedSettingsSaveResult saved = await coordinator.SaveAsync(initial with {
            MetaTube = initial.MetaTube with {
                BaseUrl = "https://mt.example.com/",
                ApiToken = "mt-secret-token-123",
                ApiTokenUpdateRequested = true,
            }
        });
        Assert.Equal("mt-secret-token-123", saved.Settings.MetaTube.ApiToken);
        Assert.False(saved.Settings.MetaTube.ApiTokenUpdateRequested);

        // Verify stored as ValueType='secret'
        await using (var conn = await OpenWriteAsync()) {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT ValueType FROM AppSettings WHERE Key='metadata.metatube.apiToken'";
            Assert.Equal("secret", Convert.ToString(await cmd.ExecuteScalarAsync()));
        }

        // Re-save with empty ApiToken and ApiTokenUpdateRequested=false MUST preserve token
        UnifiedSettingsSaveResult preserved = await coordinator.SaveAsync(saved.Settings with {
            MetaTube = saved.Settings.MetaTube with { ApiToken = "", ApiTokenUpdateRequested = false }
        });
        Assert.Equal("mt-secret-token-123", preserved.Settings.MetaTube.ApiToken);

        // ImageDownloadOptions restricts Bearer token strictly to MetaTube host
        MetadataProviderContext ctx = await providerSettings.ReadAllContextAsync();
        ImageDownloadOptions imgOpts = ImageDownloadService.OptionsForSource(ctx, "MetaTube/FANZA");
        Assert.Equal("mt.example.com", imgOpts.RestrictedHost);
        Assert.Equal("mt-secret-token-123", imgOpts.BearerToken);

        // Explicit clear removes token
        UnifiedSettingsSaveResult cleared = await coordinator.SaveAsync(preserved.Settings with {
            MetaTube = preserved.Settings.MetaTube with { ApiToken = "", ApiTokenUpdateRequested = true }
        });
        Assert.Equal("", cleared.Settings.MetaTube.ApiToken);
        Assert.Equal("", (await providerSettings.ReadMetaTubeAsync()).ApiToken);
    }

    [Fact]
    public async Task ReadOnlySafeDeleteClassifyAndMetadataRemovalIgnoreAndMoveToPendingCleanup()
    {
        await InitializeDbAsync();
        string libWritableDir = Path.Combine(tempDir, "lib_writable");
        string libReadOnlyDir = Path.Combine(tempDir, "lib_readonly");
        Directory.CreateDirectory(libWritableDir);
        Directory.CreateDirectory(Path.Combine(libReadOnlyDir, "sub"));
        string writableVideo = Path.Combine(libWritableDir, "WR-001.mp4");
        string readOnlyVideo = Path.Combine(libReadOnlyDir, "sub", "RO-001.mp4");
        await File.WriteAllBytesAsync(writableVideo, new byte[64]);
        await File.WriteAllBytesAsync(readOnlyVideo, new byte[64]);

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = await OpenWriteAsync()) {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,SourceType,IsEnabled,IsReadOnlySidecar,CreatedAt,UpdatedAt) VALUES
                  (1,'Writable','Standard','LocalStorage',1,0,$at,$at),
                  (2,'ReadOnly','Local','LocalStorage',1,1,$at,$at);
                INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,CreatedAt,UpdatedAt) VALUES
                  (1,$wDir,lower($wDir),1,$at,$at),
                  (2,$rDir,lower($rDir),1,$at,$at);
                INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES
                  (10,'WR-001','Writable Movie',$at,$at),
                  (20,'RO-001','ReadOnly Movie',$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,MediaType,FileSize,IsPrimary,CreatedAt,UpdatedAt) VALUES
                  (10,10,1,$wFile,lower($wFile),'WR-001.mp4','.mp4','Video',64,1,$at,$at),
                  (20,20,2,$rFile,lower($rFile),'RO-001.mp4','.mp4','Video',64,1,$at,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$wDir", libWritableDir);
            cmd.Parameters.AddWithValue("$rDir", libReadOnlyDir);
            cmd.Parameters.AddWithValue("$wFile", writableVideo);
            cmd.Parameters.AddWithValue("$rFile", readOnlyVideo);
            await cmd.ExecuteNonQueryAsync();
        }

        var writer = new ProductWriter(dbPath);
        var logs = new TaskLogService(dbPath);
        var safeDelete = new SafeDeleteWorkflowService(dbPath, writer, logs, () => false);

        SafeDeleteClassifyResult classified = await safeDelete.ClassifyMoviesAsync(new([10, 20]));
        Assert.Equal([10L], classified.WritableMovieIds);
        Assert.Equal([20L], classified.ReadOnlyMovieIds);

        // Execute metadata removal for read-only movie with IgnoreFutureScans=true & MoveToPendingCleanupFolder=true
        SafeDeletePreview preview = await safeDelete.PreviewAsync(new([20], "metadata", true));
        SafeDeleteLaunchResult launch = await safeDelete.ExecuteAsync(new SafeDeleteExecuteRequest(
            [20], "metadata", true, preview.ConfirmationToken,
            IgnoreFutureScans: true, MoveToPendingCleanupFolder: true));
        Assert.True(launch.TaskId > 0);
        await safeDelete.RunAsync(launch.TaskId, CancellationToken.None);

        // Movie 20 deleted from DB, original path recorded in ignore store, video moved into _LMM_待清理
        await using (var conn = await OpenWriteAsync()) {
            await using var check = conn.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM Movies WHERE Id=20";
            Assert.Equal(0L, Convert.ToInt64(await check.ExecuteScalarAsync()));
            HashSet<string> ignored = await LibraryIgnoredPathsStore.ReadAsync(conn, null, CancellationToken.None);
            Assert.Contains(LibraryIgnoredPathsStore.NormalizePath(readOnlyVideo), ignored);
        }
        string expectedMoved = Path.Combine(libReadOnlyDir, LibraryIgnoredPathsStore.PendingCleanupFolderName, "sub", "RO-001.mp4");
        Assert.False(File.Exists(readOnlyVideo));
        Assert.True(File.Exists(expectedMoved));
        Assert.True(LibraryIgnoredPathsStore.IsInsidePendingCleanupFolder(expectedMoved));

        // Verify ignored-paths listing & restore workflow on the read-only library
        var libWorkflow = new LibraryWorkflowService(dbPath);
        LibraryIgnoredPathsDto listed = await libWorkflow.GetIgnoredScanPathsAsync(2);
        Assert.Equal(1, listed.Count);
        Assert.Contains(LibraryIgnoredPathsStore.NormalizePath(readOnlyVideo), listed.Paths);
        RestoreLibraryIgnoredPathsResult restored = await libWorkflow.RestoreIgnoredScanPathsAsync(2, new(ClearAll: true));
        Assert.Equal(1, restored.RemovedCount);
        Assert.Equal(0, restored.RemainingCount);
        LibraryIgnoredPathsDto afterRestore = await libWorkflow.GetIgnoredScanPathsAsync(2);
        Assert.Equal(0, afterRestore.Count);
    }

    [Fact]
    public async Task DeletedMovieHistoryRecordsStandardAndOptionalReadOnlyExcludesLocalAndSupportsCodeCheck()
    {
        await InitializeDbAsync();
        string stdDir = Path.Combine(tempDir, "std-lib");
        string localDir = Path.Combine(tempDir, "local-lib");
        string roDir = Path.Combine(tempDir, "ro-lib");
        Directory.CreateDirectory(stdDir);
        Directory.CreateDirectory(localDir);
        Directory.CreateDirectory(roDir);
        string stdVideo = Path.Combine(stdDir, "SSIS-001.mp4");
        string ownVideo = Path.Combine(stdDir, "OWN-001.mp4");
        string localVideo = Path.Combine(localDir, "CLIP-999.mp4");
        string roVideo = Path.Combine(roDir, "RO-888.mp4");
        await File.WriteAllBytesAsync(stdVideo, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(ownVideo, [5, 6, 7, 8]);
        await File.WriteAllBytesAsync(localVideo, [9, 10, 11, 12]);
        await File.WriteAllBytesAsync(roVideo, [13, 14, 15, 16]);

        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = await OpenWriteAsync()) {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,SourceType,StorageType,IsEnabled,IsReadOnlySidecar,CreatedAt,UpdatedAt) VALUES
                  (1,'标准片库','Standard','LocalStorage','local',1,0,$at,$at),
                  (2,'短视频库','Local','LocalStorage','local',1,0,$at,$at),
                  (3,'只读库','Standard','LocalStorage','local',1,1,$at,$at);
                INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,IsEnabled,CreatedAt,UpdatedAt) VALUES
                  (1,$stdDir,$stdDir,1,1,$at,$at),
                  (2,$localDir,$localDir,1,1,$at,$at),
                  (3,$roDir,$roDir,1,1,$at,$at);
                INSERT INTO Movies(Id,Code,Title,CreatedAt,UpdatedAt) VALUES
                  (10,'SSIS-001','封面党测试片',$at,$at),
                  (11,'OWN-001','保留佳作',$at,$at),
                  (20,'CLIP-999','普通库短视频',$at,$at),
                  (30,'RO-888','只读库测试片',$at,$at);
                INSERT INTO UserMovieState(MovieId,HasUserRating,UserRating,UpdatedAt) VALUES
                  (10,1,1.0,$at),
                  (11,1,5.0,$at),
                  (20,1,2.0,$at),
                  (30,1,1.5,$at);
                INSERT INTO Actors(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES (100,'河北彩伽','河北彩伽',$at,$at);
                INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES (10,100,1);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES
                  (100,10,1,$stdVideo,$stdVideo,'SSIS-001.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at),
                  (101,11,1,$ownVideo,$ownVideo,'OWN-001.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at),
                  (200,20,2,$localVideo,$localVideo,'CLIP-999.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at),
                  (300,30,3,$roVideo,$roVideo,'RO-888.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$stdDir", stdDir);
            cmd.Parameters.AddWithValue("$localDir", localDir);
            cmd.Parameters.AddWithValue("$roDir", roDir);
            cmd.Parameters.AddWithValue("$stdVideo", stdVideo);
            cmd.Parameters.AddWithValue("$ownVideo", ownVideo);
            cmd.Parameters.AddWithValue("$localVideo", localVideo);
            cmd.Parameters.AddWithValue("$roVideo", roVideo);
            await cmd.ExecuteNonQueryAsync();
        }

        var writer = new ProductWriter(dbPath);
        var logs = new TaskLogService(dbPath);
        var permanent = new PermanentFileDeletion([stdDir, localDir, roDir], tempDir);
        var safeDelete = new SafeDeleteWorkflowService(dbPath, writer, logs, permanentFiles: permanent);
        var history = new DeletedMovieHistoryService(dbPath);

        // Preview count: Standard(10) + Local(20) -> only 1 recordable (Local strictly excluded!)
        SafeDeletePreview permPreview = await safeDelete.PreviewAsync(new SafeDeletePreviewCommand([10, 20], "permanent", true));
        Assert.Equal(1, permPreview.RecordableHistoryCount);

        SafeDeleteLaunchResult permLaunch = await safeDelete.ExecuteAsync(new SafeDeleteExecuteRequest(
            [10, 20], "permanent", true, permPreview.ConfirmationToken,
            ConfirmOriginalMedia: true, ConfirmCount: 2, AllowPermanentDelete: true,
            RecordDeletedHistory: true));
        await safeDelete.RunAsync(permLaunch.TaskId, CancellationToken.None);

        // Read-only metadata removal with RecordDeletedHistory=true
        SafeDeletePreview roPreview = await safeDelete.PreviewAsync(new SafeDeletePreviewCommand([30], "metadata", true));
        Assert.Equal(1, roPreview.RecordableHistoryCount);
        SafeDeleteLaunchResult roLaunch = await safeDelete.ExecuteAsync(new SafeDeleteExecuteRequest(
            [30], "metadata", true, roPreview.ConfirmationToken,
            IgnoreFutureScans: true, MoveToPendingCleanupFolder: false, RecordDeletedHistory: true));
        await safeDelete.RunAsync(roLaunch.TaskId, CancellationToken.None);

        // Ledger should contain SSIS-001 (Standard) and RO-888 (Imported), and NEVER CLIP-999 (Local)
        DeletedMovieHistoryPageDto page = await history.ListAsync(null, 50, 0);
        Assert.Equal(2, page.Total);
        DeletedMovieHistoryItemDto stdItem = Assert.Single(page.Items, i => i.NormalizedCode == "SSIS-001");
        Assert.Equal("封面党测试片", stdItem.Title);
        Assert.Equal("河北彩伽", stdItem.Actors);
        Assert.Equal(1.0, stdItem.LastRating);
        Assert.Equal("标准片库", stdItem.LibraryName);
        Assert.Equal("Standard", stdItem.SourceLibraryType);
        Assert.Contains(page.Items, i => i.NormalizedCode == "RO-888" && i.SourceLibraryType == "Imported");
        Assert.DoesNotContain(page.Items, i => i.NormalizedCode == "CLIP-999");

        // Search match supports compact query (ssis001 -> SSIS-001)
        IReadOnlyList<DeletedMovieHistoryItemDto> matched = await history.MatchQueryAsync("ssis001");
        Assert.Single(matched);
        Assert.Equal("SSIS-001", matched[0].DisplayCode);

        // Browser extension batch code check: owned / deleted / not_owned
        CodeCheckResponseDto check = await history.CheckCodesAsync(["OWN-001", "ssis-001", "NEVER-777"]);
        Assert.Equal(1, check.OwnedCount);
        Assert.Equal(1, check.DeletedCount);
        Assert.Equal(1, check.NotOwnedCount);
        Assert.Equal("owned", check.Items[0].Status);
        Assert.Equal(5.0, check.Items[0].Rating);
        Assert.Equal("deleted", check.Items[1].Status);
        Assert.Equal(1.0, check.Items[1].LastRating);
        Assert.Equal("not_owned", check.Items[2].Status);

        // Manual add + uncensored separator isolation (052721-001 vs 052721_001)
        await history.AddManualAsync(new AddDeletedMovieHistoryCommand("052721-001", "无码测试", null, 1, "避雷"));
        Assert.Single(await history.MatchQueryAsync("052721-001"));
        Assert.Empty(await history.MatchQueryAsync("052721_001"));

        // Re-import clears code from deleted ledger
        await using (var conn = await OpenWriteAsync()) {
            await using var tx = conn.BeginTransaction();
            await DeletedMovieHistoryService.RemoveByCodeInTransactionAsync(conn, tx, "SSIS-001");
            await tx.CommitAsync();
        }
        Assert.Empty(await history.MatchQueryAsync("SSIS-001"));

        // Clear all
        int cleared = await history.ClearAllAsync();
        Assert.Equal(2, cleared);
        Assert.Equal(0, (await history.ListAsync(null)).Total);

        // Historical import: seeds OperationAudit (1 valid deleted code + 1 owned code + 1 non-code Chinese clip) + DeletedRatingMemory
        await using (var conn = await OpenWriteAsync()) {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO OperationAudit(OperationType,EntityType,EntityId,BeforeJson,CreatedAt) VALUES
                  ('MovieDelete','Movie',901,'{"Code":"NGOD-190","FileName":"NGOD-190.mp4","Rating":1}',$at),
                  ('MovieDelete','Movie',902,'{"Code":"OWN-001","FileName":"OWN-001.mp4","Rating":5}',$at),
                  ('MovieDelete','Movie',903,'{"Code":"颜值好高的小清新短视频","FileName":"颜值好高的小清新短视频.mp4","Rating":1}',$at);
                INSERT INTO DeletedRatingMemory(FileName,NormalizedFileName,Rating,RememberedAt,SourceMovieId) VALUES
                  ('ABF-075.mp4','abf-075.mp4',4,$at,904),
                  ('RC004-TEST-001.mp4','rc004-test-001.mp4',4,$at,905);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }
        ImportHistoricalDeletedResultDto previewHist = await history.ImportHistoricalAsync(new(PreviewOnly: true, IncludeAuditLogs: true, IncludeLegacyRatingMemory: false));
        // OperationAudit holds SSIS-001, RO-888 (from earlier delete in this test) + NGOD-190 = 3 valid codes;
        // CLIP-999 (blocked prefix) and Chinese short video are filtered out as non-code (2); OWN-001 is skipped as owned (1).
        Assert.Equal(3, previewHist.AuditCandidates);
        Assert.Equal(1, previewHist.LegacyRatingCandidates);
        Assert.Equal(3, previewHist.TotalImportable);
        Assert.Equal(1, previewHist.SkippedOwnedCount);
        Assert.Equal(2, previewHist.SkippedNonCodeCount);

        ImportHistoricalDeletedResultDto importedHist = await history.ImportHistoricalAsync(new(PreviewOnly: false, IncludeAuditLogs: true, IncludeLegacyRatingMemory: true));
        Assert.Equal(4, importedHist.ImportedCount);
        DeletedMovieHistoryPageDto histAfter = await history.ListAsync(null, 50, 0);
        Assert.Equal(4, histAfter.Total);
        Assert.Contains(histAfter.Items, i => i.NormalizedCode == "NGOD-190" && i.LastRating == 1.0);
        Assert.Contains(histAfter.Items, i => i.NormalizedCode == "ABF-075" && i.LastRating == 4.0);
        Assert.DoesNotContain(histAfter.Items, i => i.NormalizedCode == "CLIP-999");
    }

    [Fact]
    public void AdaptiveHlsTranscodeAlwaysReencodesAudioForExactSeekAlignment()
    {
        string[] args = AdaptivePlaybackHlsService.BuildHlsFfmpegArguments(
            "sample.mkv", startSegment: 4, isRemux: false, deinterlace: false,
            copyAudio: true, useMp4ToAnnexB: false, threadCount: 4);
        int caIdx = Array.IndexOf(args, "-c:a");
        Assert.True(caIdx >= 0 && caIdx + 1 < args.Length);
        Assert.Equal("aac", args[caIdx + 1]);
    }

    private sealed class NoopFaceDetector : IFaceDetectionService
    {
        public Task<FaceDetectionResult> DetectAsync(string imagePath, CancellationToken cancellationToken = default)
            => Task.FromResult(new FaceDetectionResult([], "noop", false));
    }

    private sealed class NoopPersonDetector : IPersonDetectionService
    {
        public bool IsAvailable => false;
        public string? UnavailableReason => "noop";
        public Task<PersonDetectionResult> DetectAsync(string imagePath, TimeSpan timeout, CancellationToken cancellationToken = default)
            => Task.FromResult(new PersonDetectionResult(false, false, 0, 0, 0, 0, "noop"));
    }
}

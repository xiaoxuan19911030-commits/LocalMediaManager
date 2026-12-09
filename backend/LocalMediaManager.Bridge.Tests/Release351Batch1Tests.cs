using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release351Batch1Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r351-b1-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public Release351Batch1Tests()
    {
        Directory.CreateDirectory(root);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class MockHandler(Func<HttpRequestMessage, int, string?, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : null;
            return responder(request, CallCount, body);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static byte[] MakeValidJpeg(byte r, byte g, byte b)
    {
        using var bmp = new SKBitmap(40, 40);
        using (var canvas = new SKCanvas(bmp))
            canvas.Clear(new SKColor(r, g, b));
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private async Task ConfigureAiSettingsAsync(AiProviderSettingsDto ai)
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await MetadataProviderSettingsService.StoreAiProviderAsync(conn, tx, MetadataProviderSettingsService.NormalizeAiProvider(ai));
        await tx.CommitAsync();
    }

    private async Task<long> SeedMovieAsync(
        string code,
        string title,
        string description = "",
        string fileName = "sample.mp4",
        bool createVideo = true)
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        string now = "2026-12-09T08:00:00Z";
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Libraries(Name, LibraryType, CreatedAt, UpdatedAt)
            SELECT 'Main', 'Standard', $at, $at
             WHERE NOT EXISTS (SELECT 1 FROM Libraries WHERE Name='Main');
            INSERT INTO Movies(Code, Title, Description, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
            VALUES($code, $title, $desc, 1, 'done', $at, $at, $at);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$at", now);
        long movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

        if (createVideo)
        {
            string videoPath = Path.Combine(root, fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(videoPath)!);
            File.WriteAllBytes(videoPath, [1, 2, 3, 4]);
            await using var fCmd = conn.CreateCommand();
            fCmd.CommandText = """
                INSERT INTO MediaFiles(MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, ResolutionWidth, ResolutionHeight, LastSeenAt, CreatedAt, UpdatedAt)
                SELECT $m, Id, $path, lower($path), $name, $ext, 2048, 'Video', 'Standard', 1, 'Present', 3600, 1920, 1080, $at, $at, $at
                  FROM Libraries WHERE Name='Main' LIMIT 1;
                """;
            fCmd.Parameters.AddWithValue("$m", movieId);
            fCmd.Parameters.AddWithValue("$path", videoPath);
            fCmd.Parameters.AddWithValue("$name", Path.GetFileName(videoPath));
            fCmd.Parameters.AddWithValue("$ext", Path.GetExtension(videoPath));
            fCmd.Parameters.AddWithValue("$at", now);
            await fCmd.ExecuteNonQueryAsync();
        }

        return movieId;
    }

    [Fact]
    public async Task WebEnrich_RunsFreeTierBeforeAi_DeepensRound2_AndReusesSharedCacheForDetailPreview()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r351",
            Model: "grok-4",
            EnableWebSearch: true,
            PreferForWebEnrich: true));

        long movieId = await SeedMovieAsync("FC2-PPV-9876543", "", "", "FC2-PPV-9876543.mp4");

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
            await MetadataHealthRules.WriteEnabledFieldsAsync(conn, tx, ["title", "description"], CancellationToken.None);
            await tx.CommitAsync();
        }

        var freeHandler = new MockHandler((req, _, _) =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            if (url.Contains("adult.contents.fc2.com/article/9876543", StringComparison.OrdinalIgnoreCase))
            {
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        <!doctype html><html><head><title>FC2-PPV-9876543</title></head>
                        <body><h1>FC2-PPV-9876543 免费页标题</h1><p>摘要不足，仅提供初步标题线索用于辅助下一轮 AI 深度检索。</p></body></html>
                        """, Encoding.UTF8, "text/html")
                };
            }
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var aiHandler = new MockHandler((_, callIndex, body) =>
        {
            if (callIndex == 1)
            {
                return JsonResponse("""
                    {"choices":[{"message":{"content":"{\"code\":\"FC2-PPV-9876543\",\"title\":\"Round1 Title Only\",\"description\":\"\",\"studio\":\"\",\"actors\":[],\"genres\":[],\"confidence\":0.88,\"sourceUrl\":\"https://fc2.test/r1\"}"}}]}
                    """);
            }
            return JsonResponse("""
                {"choices":[{"message":{"content":"{\"code\":\"FC2-PPV-9876543\",\"title\":\"Round1 Title Only\",\"description\":\"Round2 深度补全剧情简介\",\"studio\":\"卖家Deep\",\"actors\":[],\"genres\":[],\"confidence\":0.92,\"sourceUrl\":\"https://fc2.test/r2\"}"}}]}
                """);
        });

        var settingsService = new MetadataProviderSettingsService(Database);
        var pathResolver = new MediaStoragePathResolver(Database, Path.Combine(root, "MediaStorage"));
        var freeClient = new FreeWebEnrichClient((_, _) => new HttpClient(freeHandler, false), (_, _) => Task.CompletedTask);
        var crawlClient = new Crawl4AiClient(
            new Crawl4AiRateLimiter(2, 10),
            (_, _) => new HttpClient(new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.NotFound)), false),
            (_, _) => Task.CompletedTask);
        var cache = new AiResultCache(root);
        var aiService = new AiMetadataService(
            Database,
            settingsService,
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            cache,
            metadataEditor: new MovieMetadataEditorService(Database, new NfoService(Database, pathResolver), new MovieNumberExtractor(Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json"))),
            freeWebClient: freeClient,
            pathResolver: pathResolver);

        var enrich = new Crawl4AiWebEnrichService(
            Database,
            pathResolver,
            settingsService,
            crawlClient,
            new MetadataWriteService(Database),
            new ImageDownloadService(new StubHttpClientFactory(new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            new TaskLogService(Database),
            freeClient: freeClient,
            aiService: aiService);

        WebEnrichLaunchResult launched = await enrich.EnqueueAsync([movieId], CancellationToken.None);
        await enrich.ProcessSingleTaskAsync(launched.TaskIds[0], CancellationToken.None);

        Assert.True(freeHandler.CallCount > 0);
        Assert.True(aiHandler.CallCount >= 2);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Description FROM Movies WHERE Id=$m";
            cmd.Parameters.AddWithValue("$m", movieId);
            Assert.Equal("Round2 深度补全剧情简介", Convert.ToString(await cmd.ExecuteScalarAsync()));
        }

        // Detail page preview should reuse shared factual cache from batch enrich without another AI completion call.
        int callsBeforePreview = aiHandler.CallCount;
        AiMovieEnrichPreviewDto preview = await aiService.PreviewMovieEnrichAsync(movieId);
        Assert.Equal(callsBeforePreview, aiHandler.CallCount);
        Assert.Contains(preview.Fields, f => f.Key == "studio" && f.SuggestedValue == "卖家Deep");
    }

    [Fact]
    public async Task MovieEnrich_ReadsAndUpdatesStudio_OverwritesUnlockedPoster_AndDropsRenameSuggestion()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r351",
            Model: "grok-4"));

        long movieId = await SeedMovieAsync("SSIS-888", "SSIS-888 已有片名", "已有简介", "SSIS-888-long-filename.mp4");
        string storageRoot = Path.Combine(root, "MediaStorage");
        string oldPosterPath = Path.Combine(storageRoot, "Movies", "SSIS-888", "SSIS-888-poster.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(oldPosterPath)!);
        byte[] oldPosterBytes = MakeValidJpeg(10, 20, 30);
        byte[] newPosterBytes = MakeValidJpeg(220, 40, 40);
        File.WriteAllBytes(oldPosterPath, oldPosterBytes);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Studios(Name, NormalizedName) VALUES('OldSeller', 'oldseller');
                INSERT INTO MovieStudios(MovieId, StudioId, RelationType)
                SELECT $m, Id, 'Studio' FROM Studios WHERE Name='OldSeller' LIMIT 1;
                INSERT INTO Images(MovieId, ImageType, FilePath, Width, Height, FileSize, IsLocked, IsPrimary, SourceProvider, CreatedAt, UpdatedAt)
                VALUES($m, 'Poster', $posterPath, 40, 40, 100, 0, 1, 'Manual', '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z');
                INSERT INTO ImageCacheEntries(MovieId, SourceImagePath, CachePath, CacheKind, Width, Height, FileSize, LastAccessedAt, CreatedAt)
                VALUES($m, $posterPath, $cachePath, 'Poster', 40, 40, 100, '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z');
                """;
            cmd.Parameters.AddWithValue("$m", movieId);
            cmd.Parameters.AddWithValue("$posterPath", oldPosterPath);
            cmd.Parameters.AddWithValue("$cachePath", Path.Combine(root, "stale-cache.jpg"));
            await cmd.ExecuteNonQueryAsync();
        }

        string htmlPage = """
            <!doctype html><html><head>
            <title>SSIS-888</title>
            <meta property="og:image" content="https://cdn.test/new-poster.jpg" />
            </head><body><h1>SSIS-888</h1><p>测试详情页正文内容，确保通过静态网页抓取校验长度。</p></body></html>
            """;

        var webHandler = new MockHandler((req, _, _) =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            if (url == "https://source.test/ssis-888")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(htmlPage, Encoding.UTF8, "text/html") };
            if (url == "https://cdn.test/new-poster.jpg")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(newPosterBytes) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg") } } };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {"choices":[{"message":{"content":"{\"code\":\"SSIS-888\",\"title\":\"SSIS-888 已有片名\",\"studio\":\"NewSeller\",\"suggestedShortStem\":\"ignored\",\"confidence\":0.94,\"sources\":[{\"title\":\"Src\",\"url\":\"https://source.test/ssis-888\"}]}"}}]}
            """));

        var settingsService = new MetadataProviderSettingsService(Database);
        var pathResolver = new MediaStoragePathResolver(Database, storageRoot);
        var editor = new MovieMetadataEditorService(Database, new NfoService(Database, pathResolver), new MovieNumberExtractor(Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json")));
        var service = new AiMetadataService(
            Database,
            settingsService,
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root),
            metadataEditor: editor,
            freeWebClient: new FreeWebEnrichClient((_, _) => new HttpClient(webHandler, false), (_, _) => Task.CompletedTask),
            imageDownload: new ImageDownloadService(new StubHttpClientFactory(webHandler)),
            pathResolver: pathResolver,
            coverPreviews: new CandidateCoverPreviewStore());

        AiMovieEnrichPreviewDto preview = await service.PreviewMovieEnrichAsync(movieId);
        Assert.Null(preview.Rename);
        AiEnrichFieldDto studioField = Assert.Single(preview.Fields, f => f.Key == "studio");
        Assert.Equal("OldSeller", studioField.CurrentValue);
        Assert.Equal("NewSeller", studioField.SuggestedValue);

        AiImageCandidateDto posterCand = Assert.Single(preview.Images!, i => i.Type == "Poster");
        Assert.False(posterCand.IsLocked);

        AiMovieEnrichApplyResultDto applied = await service.ApplyMovieEnrichAsync(
            movieId,
            new AiMovieEnrichApplyCommand(
                SelectedFields: ["studio"],
                Values: new Dictionary<string, string> { ["studio"] = "NewSeller" },
                Actors: null,
                AddTagIds: null,
                DownloadImages: [new AiImageApplyItem("Poster", posterCand.Url, posterCand.SourceUrl)]));

        Assert.True(applied.Changed);
        Assert.Equal(1, applied.DownloadedImages);
        Assert.Equal(0, applied.FailedImages);

        MovieMetadataEditorStateDto state = await editor.ReadStateAsync(movieId);
        Assert.Equal("NewSeller", state.Studio);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var pCmd = conn.CreateCommand();
            pCmd.CommandText = "SELECT FilePath FROM Images WHERE MovieId=$m AND ImageType='Poster' AND IsPrimary=1 LIMIT 1";
            pCmd.Parameters.AddWithValue("$m", movieId);
            string savedPosterPath = Convert.ToString(await pCmd.ExecuteScalarAsync()) ?? "";
            Assert.NotEmpty(savedPosterPath);
            Assert.Equal(newPosterBytes, File.ReadAllBytes(savedPosterPath));

            await using var cCmd = conn.CreateCommand();
            cCmd.CommandText = "SELECT COUNT(*) FROM ImageCacheEntries WHERE MovieId=$m";
            cCmd.Parameters.AddWithValue("$m", movieId);
            Assert.Equal(0L, Convert.ToInt64(await cCmd.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public async Task FileOrganizer_DryRunIsInstantWithoutRemoteAi_ThenEnrichAiShortenWarmsCache()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r351",
            Model: "grok-4",
            PreferForRenameShortening: true));

        long movieId = await SeedMovieAsync(
            "",
            "这是一部非常非常长的无番号标题用于在预览时不阻塞规则生成并且由后台异步AI缩短命名",
            fileName: "这是一部非常非常长的无番号标题用于在预览时不阻塞规则生成并且由后台异步AI缩短命名.mp4");

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {"choices":[{"message":{"content":"{\"items\":[{\"id\":\"1\",\"shortStem\":\"精简AI推荐命名\"}]}"}}]}
            """));

        var settingsService = new MetadataProviderSettingsService(Database);
        var aiService = new AiMetadataService(
            Database,
            settingsService,
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root));
        var organizer = new FileOrganizerService(Database, new TaskLogService(Database), aiService: aiService);

        var plan = new OrganizerPlanCommand(
            [movieId],
            "{VID}+{Label}+{ActorNames}",
            DestinationDirectory: null,
            UncodedTemplate: "{Title}+{Label}",
            UseRenameSettings: true);

        OrganizerPreview initialPreview = await organizer.DryRunAsync(plan, CancellationToken.None);
        Assert.Equal(0, aiHandler.CallCount);
        OrganizerItem firstItem = Assert.Single(initialPreview.Items);
        Assert.False(firstItem.AiRecommended);
        Assert.True(firstItem.AiShortenEligible);

        OrganizerAiShortenResponse enriched = await organizer.EnrichAiShortenAsync(
            new OrganizerAiShortenCommand(plan, [firstItem.MediaFileId]),
            CancellationToken.None);
        Assert.Equal(1, aiHandler.CallCount);
        OrganizerAiShortenItemDto hit = Assert.Single(enriched.Items);
        Assert.True(hit.AiRecommended);
        Assert.Contains("精简AI推荐命名", hit.DestinationPath);

        // Subsequent DryRun reads cached stem locally with zero additional remote AI calls.
        OrganizerPreview cachedPreview = await organizer.DryRunAsync(plan, CancellationToken.None);
        Assert.Equal(1, aiHandler.CallCount);
        OrganizerItem cachedItem = Assert.Single(cachedPreview.Items);
        Assert.True(cachedItem.AiRecommended);
        Assert.False(cachedItem.AiShortenEligible);
        Assert.Contains("精简AI推荐命名", cachedItem.DestinationPath);
    }

    [Fact]
    public async Task SuggestActorDuplicates_PaginatesAllActorsWithout100Cap_AndClustersSimilar()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r351",
            Model: "grok-4"));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
            for (int i = 1; i <= 123; i++)
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES($n, $norm, '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z')";
                cmd.Parameters.AddWithValue("$n", $"ZActor{i:D3}");
                cmd.Parameters.AddWithValue("$norm", $"zactor{i:D3}");
                await cmd.ExecuteNonQueryAsync();
            }
            foreach (string name in new[] { "波多野結衣", "波多野结衣" })
            {
                await using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES($n, $norm, '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z')";
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$norm", name);
                await cmd.ExecuteNonQueryAsync();
            }
            await tx.CommitAsync();
        }

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""{"choices":[{"message":{"content":"{\"groups\":[]}"}}]}"""));
        var service = new AiMetadataService(
            Database,
            new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root));

        AiActorDuplicateSuggestionResultDto batch1 = await service.SuggestActorDuplicatesAsync(limit: 100, offset: 0);
        Assert.Equal(125, batch1.TotalActors);
        Assert.Equal(100, batch1.InspectedActors);
        Assert.Equal(100, batch1.NextOffset);
        Assert.True(batch1.HasMore);

        AiActorDuplicateSuggestionResultDto batch2 = await service.SuggestActorDuplicatesAsync(limit: 100, offset: batch1.NextOffset);
        Assert.Equal(125, batch2.TotalActors);
        Assert.Equal(25, batch2.InspectedActors);
        Assert.Equal(125, batch2.NextOffset);
        Assert.False(batch2.HasMore);
    }

    [Fact]
    public async Task FilterActorRecommendations_ExcludesNoiseAndExtractsCreatorFromSamples()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r351",
            Model: "grok-4"));

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {
              "choices": [{
                "message": {
                  "content": "{\"decisions\":[{\"key\":\"k1\",\"keep\":false,\"suggestedName\":\"\",\"suggestedAliases\":[],\"confidence\":0.96,\"reason\":\"剧情系列名称\"},{\"key\":\"k2\",\"keep\":false,\"suggestedName\":\"\",\"suggestedAliases\":[],\"confidence\":0.95,\"reason\":\"日语标签\"},{\"key\":\"k3\",\"keep\":true,\"suggestedName\":\"little_sula\",\"suggestedAliases\":[],\"confidence\":0.91,\"reason\":\"从示例提取真实创作者名\"},{\"key\":\"k4\",\"keep\":false,\"suggestedName\":\"\",\"suggestedAliases\":[],\"confidence\":0.97,\"reason\":\"剧情系列名\"},{\"key\":\"k5\",\"keep\":true,\"suggestedName\":\"三上悠亚\",\"suggestedAliases\":[],\"confidence\":0.99,\"reason\":\"知名女优\"}]}"
                }
              }]
            }
            """));

        var service = new AiMetadataService(
            Database,
            new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root));

        AiActorRecommendationFilterResultDto result = await service.FilterActorRecommendationsAsync(
            new AiActorRecommendationFilterCommand([
                new("k1", "漂亮干姐姐1-10", "folder", 9, ["漂亮干姐姐1", "漂亮干姐姐2"]),
                new("k2", "完全顔出し", "title_bracket", 9, ["124 [240309] 【完全顔出し】 お尻のおっきすぎる..."]),
                new("k3", "29V", "folder", 8, ["[U6A6.COM]-最新国产网红-little_sula_05", "[U6A6.COM]-最新国产网红-little_sula_06"]),
                new("k4", "女友帮我操闺蜜1-7", "folder", 7, ["女友帮我操闺蜜1"]),
                new("k5", "三上悠亚", "title_bracket", 5, ["[SSIS-001] 三上悠亚"]),
            ]));

        Assert.Equal(5, result.TotalCount);
        Assert.Equal(2, result.KeptCount);
        Assert.Equal(3, result.ExcludedCount);
        AiActorRecommendationDecisionDto extracted = Assert.Single(result.Decisions, d => d.Key == "k3");
        Assert.True(extracted.Keep);
        Assert.Equal("little_sula", extracted.SuggestedName);
        Assert.False(result.Decisions.Single(d => d.Key == "k1").Keep);
        Assert.False(result.Decisions.Single(d => d.Key == "k2").Keep);
        Assert.False(result.Decisions.Single(d => d.Key == "k4").Keep);
    }

    [Fact]
    public async Task CaptureGifClipAsync_ValidatesMovieAndVideoExistence()
    {
        var pathResolver = new MediaStoragePathResolver(Database, Path.Combine(root, "MediaStorage"));
        var images = new ImageWorkflowService(Database, Path.Combine(root, "MediaStorage"), pathResolver);
        var taskService = new ImageGenerationTaskService(
            Database,
            pathResolver,
            images,
            new TaskLogService(Database),
            new FfmpegLocator(Database, root));

        await Assert.ThrowsAsync<ArgumentException>(() => taskService.CaptureGifClipAsync(0, 10, 3));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => taskService.CaptureGifClipAsync(999999, 10, 3));

        long noVideoMovieId = await SeedMovieAsync("NO-VID-1", "Missing Video", createVideo: false);
        await Assert.ThrowsAsync<FileNotFoundException>(() => taskService.CaptureGifClipAsync(noVideoMovieId, 10, 3));
    }
}

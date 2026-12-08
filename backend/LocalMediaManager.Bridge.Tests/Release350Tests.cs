using System.Net;
using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release350Tests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r350-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string StorageRoot => Path.Combine(root, "storage");

    public Release350Tests()
    {
        Directory.CreateDirectory(root);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static byte[] CreateValidJpeg(int w = 64, int h = 64)
    {
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap)) canvas.Clear(SKColors.SteelBlue);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 85);
        return data.ToArray();
    }

    private static byte[] CreateMinimalValidGif()
    {
        // Valid GIF89a 1x1 RGB frame (passes both ImageFileValidator magic header and image/gif signature checks)
        return
        [
            0x47, 0x49, 0x46, 0x38, 0x39, 0x61, // GIF89a
            0x01, 0x00, 0x01, 0x00,             // 1x1
            0x80, 0x00, 0x00,                   // GCT follows
            0xFF, 0x00, 0x00, 0x00, 0x00, 0x00, // 2 colors
            0x21, 0xF9, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, // GCE
            0x2C, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00, // Image desc
            0x02, 0x02, 0x44, 0x01, 0x00,       // Image data
            0x3B                                // Trailer
        ];
    }

    private async Task ConfigureSettingsAsync(AiProviderSettingsDto? ai = null, MetadataHealthSettingsDto? health = null)
    {
        var settings = new MetadataProviderSettingsService(Database);
        var resolver = new MediaStoragePathResolver(Database, root);
        var coordinator = new SettingsSaveCoordinator(
            Database,
            root,
            Path.Combine(root, "legacy.db"),
            settings,
            new NfoService(Database, resolver),
            new PlaybackSettingsService(Database, Path.Combine(root, "legacy.db")));
        var unified = SettingsDefaults.UnifiedForEnvironment(root, Database);
        if (ai is not null) unified = unified with { AiProvider = ai };
        if (health is not null) unified = unified with { MetadataHealth = health };
        await coordinator.SaveAsync(unified, createMissingMediaStorageRoot: true);
    }

    [Fact]
    public async Task SearchQueryParserAndProductReaderSupportRichChineseFilters()
    {
        // 1. Parse Chinese star ratings, year ranges, duration comparisons, and status/image tokens
        SearchCriteria c1 = SearchQueryParser.Parse("五星以上 三上悠亚 2022到2024年 时长大于120分钟 没看过 缺封面 缺演员");
        Assert.NotNull(c1.Rating);
        Assert.Equal(SearchComparison.GreaterThanOrEqual, c1.Rating!.Comparison);
        Assert.Equal(5.0, c1.Rating.Value);
        Assert.NotNull(c1.Year);
        Assert.Equal(SearchComparison.GreaterThanOrEqual, c1.Year!.Comparison);
        Assert.Equal(2022, c1.Year.Value);
        Assert.NotNull(c1.YearMax);
        Assert.Equal(SearchComparison.LessThanOrEqual, c1.YearMax!.Comparison);
        Assert.Equal(2024, c1.YearMax.Value);
        Assert.NotNull(c1.DurationMinutes);
        Assert.Equal(SearchComparison.GreaterThan, c1.DurationMinutes!.Comparison);
        Assert.Equal(120, c1.DurationMinutes.Value);
        Assert.Equal(false, c1.Watched);
        Assert.Equal("missing-cover", c1.ImageStatusHint);
        Assert.True(c1.MissingActors);
        Assert.Contains("三上悠亚", c1.Keywords);

        IReadOnlyList<AiNaturalSearchChipDto> chips = SearchQueryParser.DescribeParsedChips(c1);
        Assert.Contains(chips, ch => ch.Label == "年份 >= 2022");
        Assert.Contains(chips, ch => ch.Label == "年份 <= 2024");
        Assert.Contains(chips, ch => ch.Label.Contains("时长") && ch.Label.Contains("120"));
        Assert.Contains(chips, ch => ch.Label.Contains("缺封面"));
        Assert.Contains(chips, ch => ch.Label.Contains("缺演员"));

        // 2. End-to-end ProductReader AdvancedSearch SQL filtering with duration/year range/missing actors/image status
        string now = "2026-12-08T10:00:00Z";
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt)
                VALUES(1,'Std','Standard',0,1,0,$at,$at);
                INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES
                  (1,'FIT-001','Hit Unwatched','2023-06-01',8100,1,'Matched',$at,$at,$at),
                  (2,'FIT-002','Too Short','2023-06-01',3600,1,'Matched',$at,$at,$at),
                  (3,'FIT-003','Has Actor','2023-06-01',8100,1,'Matched',$at,$at,$at),
                  (4,'FIT-004','Wrong Year','2020-01-01',8100,1,'Matched',$at,$at,$at);
                INSERT INTO UserMovieState(MovieId,HasUserRating,UserRating,PlayCount,UpdatedAt)
                VALUES
                  (1,1,5,0,$at),
                  (2,1,5,0,$at),
                  (3,1,5,0,$at),
                  (4,1,5,0,$at);
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES
                  (1,1,'C:\v\FIT-001.mp4','c:\v\fit-001.mp4','FIT-001.mp4',100,'Video','Standard',1,'Present',8100,$at,$at),
                  (2,1,'C:\v\FIT-002.mp4','c:\v\fit-002.mp4','FIT-002.mp4',100,'Video','Standard',1,'Present',3600,$at,$at),
                  (3,1,'C:\v\FIT-003.mp4','c:\v\fit-003.mp4','FIT-003.mp4',100,'Video','Standard',1,'Present',8100,$at,$at),
                  (4,1,'C:\v\FIT-004.mp4','c:\v\fit-004.mp4','FIT-004.mp4',100,'Video','Standard',1,'Present',8100,$at,$at);
                INSERT INTO Actors(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(1,'Actress A','actress a',$at,$at);
                INSERT INTO MovieActors(MovieId,ActorId) VALUES(3,1);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        MediaPageDto page = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "五星以上 2022到2024年 时长大于120分钟 没看过 缺演员 缺封面",
            null, null, null, null, null, null, null, null, 0, "all", "all", "all", "all", null, "newest", 24, 0);
        var match = Assert.Single(page.Items);
        Assert.Equal(1, match.DataId);
    }

    [Fact]
    public async Task AiProviderClientRetriesWithoutTemperatureOnHttp400AndParsesUnclosedThink()
    {
        var bodies = new List<string>();
        var handler = new StubHttpHandler(req =>
        {
            string body = req.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            bodies.Add(body);
            if (body.Contains("\"temperature\"", StringComparison.Ordinal))
            {
                return JsonResponse("""{"error":{"message":"Unsupported parameter: 'temperature' is not supported with this model (gpt-5)."}}""", HttpStatusCode.BadRequest);
            }
            // Also verify unclosed <think> + fenced JSON extraction
            return JsonResponse("""
            {
              "choices": [
                {
                  "message": {
                    "content": "<think>still thinking internally about {not real json}...\n```json\n{\"title\":\"Extracted Title\",\"ok\":true}\n```"
                  }
                }
              ]
            }
            """);
        });

        var client = new AiProviderClient((_, _) => new HttpClient(handler, disposeHandler: false));
        var cfg = new AiProviderSettingsDto(true, "https://relay.test/v1", "sk-test-key", "gpt-5", "chat_completions", EnableWebSearch: false);
        AiCallResult result = await client.CompleteJsonAsync(cfg, null, "sys", "user", allowWebSearch: false);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(2, bodies.Count);
        Assert.Contains("\"temperature\"", bodies[0]);
        Assert.DoesNotContain("\"temperature\"", bodies[1]);
        using JsonDocument doc = JsonDocument.Parse(result.JsonText!);
        Assert.Equal("Extracted Title", doc.RootElement.GetProperty("title").GetString());
    }

    [Fact]
    public async Task ParseNaturalSearchAsyncFallsBackToLocalChipsOnProviderFailure()
    {
        await ConfigureSettingsAsync(new AiProviderSettingsDto(true, "https://relay.test/v1", "sk-test-key", "gpt-5", "chat_completions", EnableWebSearch: false));
        var failingHandler = new StubHttpHandler(_ => JsonResponse("""{"error":{"message":"upstream down"}}""", HttpStatusCode.BadGateway));
        var aiClient = new AiProviderClient((_, _) => new HttpClient(failingHandler, disposeHandler: false));
        var aiService = new AiMetadataService(Database, new MetadataProviderSettingsService(Database), aiClient, new AiResultCache(Database));

        AiNaturalSearchParseResultDto res = await aiService.ParseNaturalSearchAsync("四星以上 2023年 缺封面", CancellationToken.None);
        Assert.False(res.UsedAi);
        Assert.NotEmpty(res.Chips);
        Assert.Contains(res.Chips, ch => ch.Label.Contains("年份") && ch.Label.Contains("2023"));
        Assert.Contains(res.Chips, ch => ch.Label.Contains("缺封面"));
        Assert.Contains("本地规则", res.Explanation);
    }

    [Fact]
    public async Task WebEnrichUncappedEnqueueFc2TokenMatchAndDisplayLabelTests()
    {
        // 1. Over-50 batch enqueue succeeds uncapped & exposes "AI 补全" label in Tasks
        string now = "2026-12-08T10:00:00Z";
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at);
                WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<55)
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                SELECT x,'CODE-'||printf('%03d',x),'Movie '||x,3600,0,'Unmatched',$at,$at,$at FROM n;
                WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<55)
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                SELECT x,x,1,'C:\v\CODE-'||x||'.mp4','c:\v\code-'||x||'.mp4','CODE-'||x||'.mp4',100,'Video','Standard',1,'Present',$at,$at FROM n;
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        await ConfigureSettingsAsync(new AiProviderSettingsDto(true, "https://relay.test/v1", "sk-test-key", "gpt-5"));
        var freeClient = new FreeWebEnrichClient((_, _) => new HttpClient(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)), disposeHandler: false));
        var settingsService = new MetadataProviderSettingsService(Database);
        var enrich = new Crawl4AiWebEnrichService(
            Database,
            new MediaStoragePathResolver(Database, root),
            settingsService,
            client: null,
            new MetadataWriteService(Database),
            new ImageDownloadService(new StubHttpClientFactory(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            new TaskLogService(Database),
            freeClient: freeClient);

        long[] batchIds = Enumerable.Range(1, 55).Select(i => (long)i).ToArray();
        WebEnrichLaunchResult launch = await enrich.EnqueueAsync(batchIds);
        Assert.Equal(55, launch.Count);
        Assert.Contains("AI 补全", launch.Message);

        // Verify ReadTasksAsync returns all 55 WebEnrich tasks and TaskName fallback for codeless WebEnrich displays "AI 补全"
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var ins = conn.CreateCommand();
            ins.CommandText = "INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,CreatedAt,UpdatedAt) VALUES('WebEnrich','Pending','Pending',0,1,0,$at,$at)";
            ins.Parameters.AddWithValue("$at", now);
            await ins.ExecuteNonQueryAsync();
        }
        IReadOnlyList<TaskDto> tasks = await ProductReader.ReadTasksAsync(Database, 100);
        Assert.Equal(56, tasks.Count(t => t.Type == "WebEnrich"));
        Assert.Contains(tasks, t => t.Type == "WebEnrich" && t.Name == "AI 补全");

        // 2. FC2-1050737 vs FC2-PPV-1050737 token matching (including forum snippets)
        Assert.True(Crawl4AiWebEnrichService.ContainsCodeTokenForRow(
            "初撮り FC2-1050737 / 2019-10-21 本庄かなこ",
            "jkforum.net",
            "https://www.jkforum.net/thread-1.html",
            "FC2-PPV-1050737"));
        Assert.False(Crawl4AiWebEnrichService.ContainsCodeTokenForRow(
            "unrelated FC2-9999999",
            "jkforum.net",
            "https://www.jkforum.net/thread-2.html",
            "FC2-PPV-1050737"));
    }

    [Fact]
    public async Task CandidateCoverPreviewForwardsRefererAndRetriesWithoutRefererOn403()
    {
        await ConfigureSettingsAsync();
        var seenReferers = new List<string?>();
        byte[] jpeg = CreateValidJpeg();
        var handler = new StubHttpHandler(req =>
        {
            string? refHeader = req.Headers.Referrer?.ToString();
            seenReferers.Add(refHeader);
            if (!string.IsNullOrEmpty(refHeader))
                return new HttpResponseMessage(HttpStatusCode.Forbidden);
            var ok = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(jpeg) };
            ok.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
            return ok;
        });

        var store = new CandidateCoverPreviewStore();
        string? token = store.Register("https://cdn.example.test/cover.jpg", "WebSearch", "https://page.example.test/item/1");
        Assert.NotNull(token);

        IResult result = await CandidateCoverPreviewEndpoint.FetchAsync(
            token!,
            store,
            new MetadataProviderSettingsService(Database),
            new StubHttpClientFactory(handler),
            CancellationToken.None);

        var httpCtx = new DefaultHttpContext {
            Response = { Body = new MemoryStream() },
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider()
        };
        await result.ExecuteAsync(httpCtx);
        Assert.Equal(StatusCodes.Status200OK, httpCtx.Response.StatusCode);
        Assert.Equal(2, seenReferers.Count);
        Assert.Equal("https://page.example.test/item/1", seenReferers[0]);
        Assert.Null(seenReferers[1]);
    }

    [Fact]
    public async Task SmartOrganizationSeparatesMetadataAndImagesAndRoutesScreenshotVsSyncRepair()
    {
        await ConfigureSettingsAsync(health: new MetadataHealthSettingsDto(["code", "title", "releaseDate", "poster", "fanart", "screenshot"]));
        string now = "2026-12-08T10:00:00Z";
        string poster1 = Path.Combine(StorageRoot, "Posters", "STD-1.jpg");
        string fanart1 = Path.Combine(StorageRoot, "Fanart", "STD-1.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(poster1)!);
        Directory.CreateDirectory(Path.GetDirectoryName(fanart1)!);
        await File.WriteAllBytesAsync(poster1, CreateValidJpeg());
        await File.WriteAllBytesAsync(fanart1, CreateValidJpeg());

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt)
                VALUES(1,'Std','Standard',0,1,0,$at,$at),(2,'Local','Local',0,1,1,$at,$at);
                INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES
                  (1,'STD-1','Std Shot Only','2025-01-01',3600,1,'Matched',$at,$at,$at),
                  (2,'STD-2','',NULL,3600,0,'Unmatched',$at,$at,$at),
                  (3,'','Local No Shot',NULL,3600,0,'Unmatched',$at,$at,$at),
                  (4,'STD-4','Ignored Shot Movie','2025-01-01',3600,1,'Matched',$at,$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES
                  (1,1,1,'C:\v\STD-1.mp4','c:\v\std-1.mp4','STD-1.mp4',100,'Video','Standard',1,'Present',$at,$at),
                  (2,2,1,'C:\v\STD-2.mp4','c:\v\std-2.mp4','STD-2.mp4',100,'Video','Standard',1,'Present',$at,$at),
                  (3,3,2,'C:\v\LOCAL-3.mp4','c:\v\local-3.mp4','LOCAL-3.mp4',100,'Video','Local',1,'Present',$at,$at),
                  (4,4,1,'C:\v\STD-4.mp4','c:\v\std-4.mp4','STD-4.mp4',100,'Video','Standard',1,'Present',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,ValidationStatus,CreatedAt,UpdatedAt)
                VALUES
                  (1,'Poster',$p1,1,'Valid',$at,$at),(1,'Fanart',$f1,1,'Valid',$at,$at),
                  (4,'Poster',$p1,1,'Valid',$at,$at),(4,'Fanart',$f1,1,'Valid',$at,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$p1", poster1);
            cmd.Parameters.AddWithValue("$f1", fanart1);
            await cmd.ExecuteNonQueryAsync();
        }
        await MetadataHealthRules.UpdateIgnoredMovieIdsAsync(Database, [4L], ignore: true);

        SmartOrganizationReportDto fullReport = await SmartOrganizationReader.ReadAsync(Database, "all", 500, forceRefresh: true);
        // 1. Metadata issues must NOT include any image fields (Poster/Fanart/Screenshot); Movie 1 (only missing screenshot) is NOT in metadata.
        SmartOrganizationIssueDto[] metaIssues = fullReport.Issues.Where(i => i.Category == "metadata").ToArray();
        Assert.DoesNotContain(metaIssues, i => i.MovieId == 1);
        Assert.All(metaIssues, i => Assert.DoesNotContain(i.MissingFields ?? [], f => f is "封面" or "背景图" or "视频截图" or "剧照 / 预览图"));

        // 2. Images category includes screenshot-only Movie 1, full-missing Movie 2, Local Movie 3, and places ignored Movie 4 in IgnoredImageIssues.
        SmartOrganizationIssueDto[] imgIssues = fullReport.Issues.Where(i => i.Category == "images").ToArray();
        Assert.Contains(imgIssues, i => i.MovieId == 1 && i.MissingFields is ["视频截图"]);
        Assert.Contains(imgIssues, i => i.MovieId == 2 && i.MissingFields is not null && i.MissingFields.Contains("封面") && i.MissingFields.Contains("视频截图"));
        Assert.Contains(imgIssues, i => i.MovieId == 3);
        Assert.DoesNotContain(imgIssues, i => i.MovieId == 4);
        Assert.Contains(fullReport.IgnoredImageIssues ?? [], i => i.Category == "images" && i.MovieId == 4);
        Assert.Equal(2L, fullReport.ImageRepairBreakdown!.MissingScreenshot);

        // 3. ReadImageIssueIdsAsync defaults exclude local/ignored; includeLocalMissingVisual returns [1, 2, 3].
        long[] defaultRepairIds = await SmartOrganizationReader.ReadImageIssueIdsAsync(Database);
        long[] allRepairIds = await SmartOrganizationReader.ReadImageIssueIdsAsync(Database, includeLocalMissingVisual: true);
        Assert.Equal([1L, 2L], defaultRepairIds);
        Assert.Equal([1L, 2L, 3L], allRepairIds);

        // 4. Unified EnqueueImageRepairAsync routes:
        // - Movie 1 (screenshot only) -> Screenshot FFmpeg task (no Sync task)
        // - Movie 2 (poster+fanart+screenshot) -> Sync task AND companion Screenshot FFmpeg task
        // - Movie 3 (local no visual) -> Screenshot FFmpeg task (no Sync task)
        var resolver = new MediaStoragePathResolver(Database, root);
        var settings = new MetadataProviderSettingsService(Database);
        var logs = new TaskLogService(Database);
        var imageWorkflow = new ImageWorkflowService(Database, StorageRoot, resolver);
        var imageTasks = new ImageGenerationTaskService(Database, resolver, imageWorkflow, logs, new FfmpegLocator(Database, root, searchEnvironmentPath: false));
        var stubHttpFactory = new StubHttpClientFactory(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var diagnostics = new ProviderDiagnosticsService(settings, new MetaTubeProvider(stubHttpFactory), new JavBusProvider(stubHttpFactory));
        using var executor = new MetadataSyncExecutor(
            Database, resolver, settings, diagnostics,
            new MetaTubeProvider(new StubHttpClientFactory(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            new MetadataWriteService(Database),
            new ImageDownloadService(new StubHttpClientFactory(new StubHttpHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            new NfoService(Database, resolver),
            logs,
            imageTasks: imageTasks);

        IReadOnlyList<ImageRepairTask> repairTasks = await executor.EnqueueImageRepairAsync(new(All: true));
        ImageRepairTask t1 = Assert.Single(repairTasks, t => t.MovieId == 1);
        ImageRepairTask t2 = Assert.Single(repairTasks, t => t.MovieId == 2);
        ImageRepairTask t3 = Assert.Single(repairTasks, t => t.MovieId == 3);
        Assert.Equal("Screenshot", t1.TaskType);
        Assert.Equal("Sync", t2.TaskType);
        Assert.Contains("截图任务", t2.Message);
        Assert.Equal("Screenshot", t3.TaskType);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Tasks WHERE TaskType='Sync' AND CurrentMovieId IN (1,3)";
            Assert.Equal(0L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
            await using var shotCmd = conn.CreateCommand();
            shotCmd.CommandText = "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND CurrentMovieId IN (1,2,3)";
            Assert.Equal(3L, Convert.ToInt64(await shotCmd.ExecuteScalarAsync()));
        }

        // 5. Preview repair helper checks MissingRepairImagesAsync(includePreview: true) and AttachRepairImageAsync("Preview")
        Assert.Contains("Preview", await imageWorkflow.MissingRepairImagesAsync(1, CancellationToken.None, includePreview: true));
        string previewPath = Path.Combine(StorageRoot, "Previews", "STD-1-p1.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(previewPath)!);
        await File.WriteAllBytesAsync(previewPath, CreateValidJpeg());
        Assert.True(await imageWorkflow.AttachRepairImageAsync(1, "Preview", previewPath, "MetaTube", CancellationToken.None));
        Assert.DoesNotContain("Preview", await imageWorkflow.MissingRepairImagesAsync(1, CancellationToken.None, includePreview: true));
    }

    [Fact]
    public async Task GifSupportsUniqueFilenamesMultipleUploadsAndRejectsNonGif()
    {
        await ConfigureSettingsAsync();
        string now = "2026-12-08T10:00:00Z";
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at);
                INSERT INTO Movies(Id,Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES(1,'GIF-001','Gif Movie',1,'Matched',$at,$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(1,1,1,'C:\v\GIF-001.mp4','c:\v\gif-001.mp4','GIF-001.mp4',100,'Video','Standard',1,'Present',$at,$at);
                """;
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        var resolver = new MediaStoragePathResolver(Database, root);
        MediaStorageResourcePath gifA = await resolver.ResolveForMovieAsync(1, "GIF", ".gif", null, "u1");
        MediaStorageResourcePath gifB = await resolver.ResolveForMovieAsync(1, "GIF", ".gif", null, "u2");
        Assert.NotEqual(gifA.FullPath, gifB.FullPath);
        Assert.EndsWith("-u1.gif", gifA.FullPath, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("-u2.gif", gifB.FullPath, StringComparison.OrdinalIgnoreCase);

        string gifSource1 = Path.Combine(root, "src1.gif");
        string gifSource2 = Path.Combine(root, "src2.gif");
        string jpgSource = Path.Combine(root, "not-gif.jpg");
        await File.WriteAllBytesAsync(gifSource1, CreateMinimalValidGif());
        await File.WriteAllBytesAsync(gifSource2, CreateMinimalValidGif());
        await File.WriteAllBytesAsync(jpgSource, CreateValidJpeg());

        var workflow = new ImageWorkflowService(Database, StorageRoot, resolver);
        await workflow.ReplaceAsync(1, "GIF", gifSource1);
        await workflow.ReplaceAsync(1, "GIF", gifSource2);
        await Assert.ThrowsAsync<InvalidDataException>(() => workflow.ReplaceAsync(1, "GIF", jpgSource));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='GIF'";
            Assert.Equal(2L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public void VisualDuplicateCenterCropComparisonAndCompanionCacheRoundTrip()
    {
        var fullA = new DenseVideoFingerprint(1, 10, 1000, 111, 600d, 2,
            [new(30f, 0x1111111111111111UL), new(90f, 0x2222222222222222UL), new(150f, 0x3333333333333333UL), new(210f, 0x4444444444444444UL)]);
        var cropA = new DenseVideoFingerprint(1, 10, 1000, 111, 600d, 2,
            [new(30f, 0xAAAAAAAAAAAAAAAAUL), new(90f, 0xBBBBBBBBBBBBBBBBUL), new(150f, 0xCCCCCCCCCCCCCCCCUL), new(210f, 0xDDDDDDDDDDDDDDDDUL)]);

        // Re-encoded / heavily letterboxed fullB matches center cropA closely even though fullA vs fullB differs across all bits
        var fullB = new DenseVideoFingerprint(2, 20, 900, 222, 600d, 2,
            [new(30f, 0xAAAAAAAAAAAAAAAAUL), new(90f, 0xBBBBBBBBBBBBBBBBUL), new(150f, 0xCCCCCCCCCCCCCCCCUL), new(210f, 0xDDDDDDDDDDDDDDDDUL)]);

        DenseMatchResult direct = VisualDuplicateService.CompareDenseFingerprints(fullA, fullB, 8, "cross");
        Assert.False(direct.Matched);

        DenseMatchResult crossScale = VisualDuplicateService.CompareDenseFingerprintsWithCrop(fullA, cropA, fullB, null, 8, "cross");
        Assert.True(crossScale.Matched);
        Assert.Equal(4, crossScale.MatchedFrames);

        // Cross-scale comparison uses tightened threshold max(4, maxDistance - 1): 8-bit diff fails at maxDistance=8, 7-bit diff passes
        static ulong FlipLowBits(ulong h, int bitCount) => h ^ ((1UL << bitCount) - 1UL);
        var fullExactMaxDiff = new DenseVideoFingerprint(3, 30, 900, 333, 600d, 2,
            cropA.Samples.Select(s => new DenseFrameSample(s.Second, FlipLowBits(s.Hash, 8))).ToArray());
        var fullTightMatch = new DenseVideoFingerprint(4, 40, 900, 444, 600d, 2,
            cropA.Samples.Select(s => new DenseFrameSample(s.Second, FlipLowBits(s.Hash, 7))).ToArray());
        Assert.False(VisualDuplicateService.CompareDenseFingerprintsWithCrop(fullA, cropA, fullExactMaxDiff, null, 8, "cross").Matched);
        Assert.True(VisualDuplicateService.CompareDenseFingerprintsWithCrop(fullA, cropA, fullTightMatch, null, 8, "cross").Matched);

        // Save/Load companion fingerprints-crop-v1.bin round-trip
        string cacheDir = Path.Combine(root, "vfp-cache");
        string cropBin = Path.Combine(cacheDir, "fingerprints-crop-v1.bin");
        VisualDuplicateService.SaveDenseIndex(cacheDir, cropBin, new Dictionary<long, DenseVideoFingerprint> { [10L] = cropA });
        Dictionary<long, DenseVideoFingerprint> loaded = VisualDuplicateService.LoadDenseIndex(cropBin);
        Assert.True(loaded.TryGetValue(10L, out DenseVideoFingerprint? restored));
        Assert.Equal(cropA.Samples.Count, restored!.Samples.Count);
        Assert.Equal(cropA.Samples[0].Hash, restored.Samples[0].Hash);
    }
}

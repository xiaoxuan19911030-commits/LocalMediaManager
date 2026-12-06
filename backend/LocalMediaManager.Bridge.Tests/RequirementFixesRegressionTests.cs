using System.Net;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class RequirementFixesRegressionTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-req-fixes-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public RequirementFixesRegressionTests()
    {
        Directory.CreateDirectory(root);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private static string FindRulesPath()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null) {
            string direct = Path.Combine(dir, "movie-number-rules.json");
            if (File.Exists(direct)) return direct;
            string bridge = Path.Combine(dir, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(bridge)) return bridge;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new FileNotFoundException("movie-number-rules.json not found");
    }

    // #5: Movie number extraction on real NAS problem filenames
    [Theory]
    [InlineData("madoubt.com 322835.xyz MIKR-048", "MIKR-048")]
    [InlineData("madoubt.com 322835.xyz MIKR-048.mp4", "MIKR-048")]
    [InlineData("soav00038hhb.mp4", "SOAV-038")]
    [InlineData("@cawb00035hhb_rfdertr-v6ltx.mp4", "CAWB-035")]
    [InlineData("dic00071.mp4", "DIC-071")]
    [InlineData("MKBD_S03-MaRieS.mp4", "MKBD-S03")]
    [InlineData("SNOS-25260FPS.mp4", "SNOS-252")]
    [InlineData("第一會所新片@SIS001@SNOS-339.mp4", "SNOS-339")]
    [InlineData("SQTE-677S.mp4", "SQTE-677")]
    [InlineData("JERA-041J.mp4", "JERA-041")]
    [InlineData("SONE955C.mp4", "SONE-955")]
    [InlineData("SNOS-141ch.mp4", "SNOS-141")]
    [InlineData("dccdom.com@CAWD797C.mp4", "CAWD-797")]
    [InlineData("shkd00775hhb.mp4", "SHKD-775")]
    [InlineData("@cawb00012hhb_rfdertr-v6LTXmax.mp4", "CAWB-012")]
    [InlineData("061315_097+三星+无码.mp4", "061315_097")]
    [InlineData("062620-001+四星+无码+紧身裤.mp4", "062620-001")]
    [InlineData("072315_120+三星+无码.mp4", "072315_120")]
    public void MovieNumberExtractorHandlesRealWorldNasFilenames(string fileName, string expected)
    {
        var extractor = new MovieNumberExtractor(FindRulesPath());
        MovieNumberExtractionResult result = extractor.Extract(fileName);
        Assert.Equal(expected, result.NormalizedNumber);
        Assert.True(result.Confidence >= 0.70, $"Expected confidence >= 0.70 for {fileName}, got {result.Confidence}");
    }

    [Fact]
    public void MovieNumberEquivalenceHandlesLeadingZerosAndSubSeries()
    {
        var extractor = new MovieNumberExtractor(FindRulesPath());
        Assert.True(extractor.AreEquivalent("DIC-071", "DIC-0071"));
        Assert.True(extractor.AreEquivalent("DIC-071", "DIC-00071"));
        Assert.True(extractor.AreEquivalent("SOAV-038", "SOAV-00038"));
        Assert.True(extractor.AreEquivalent("MKBD-S03", "MKBD-S03"));
        Assert.False(extractor.AreEquivalent("DIC-071", "DIC-072"));
    }

    // #5: Filename suffix custom-tag recognition & backfill
    [Theory]
    [InlineData("SONE-104-UC.mp4", new[] { "无码", "字幕" })]
    [InlineData("SONE-104-CU.mp4", new[] { "无码", "字幕" })]
    [InlineData("SONE955C.mp4", new[] { "字幕" })]
    [InlineData("mida-574ch.mp4", new[] { "字幕" })]
    [InlineData("[中文字幕] SNOS-141.mp4", new[] { "字幕" })]
    [InlineData("FNS-083_UN.mp4", new[] { "无码" })]
    [InlineData("@fsdss-525_PJ.mp4", new[] { "AI-破解" })]
    [InlineData("@SNOS-334_LTX.mp4", new[] { "AI-破解" })]
    [InlineData("PRWF-017_restored.mp4", new[] { "AI-破解" })]
    [InlineData("PRWF-017_restored-C.mp4", new[] { "AI-破解", "字幕" })]
    [InlineData("PRWF-017_AI_restored.mp4", new[] { "AI-破解" })]
    [InlineData("SONE-104 无码破解.mp4", new[] { "AI-破解" })]
    [InlineData("SONE-104 无码流出.mp4", new[] { "无码" })]
    [InlineData("C-2237.mp4", new string[0])]
    [InlineData("U-123.mp4", new string[0])]
    public void FilenameSuffixTagServiceDetectsExpectedCustomTagsWithoutFalsePositives(string fileName, string[] expectedTags)
    {
        IReadOnlyList<string> detected = FilenameSuffixTagService.DetectTags(fileName).Select(x => x.Tag).ToArray();
        foreach (string expected in expectedTags)
            Assert.Contains(expected, detected);
        Assert.Equal(expectedTags.Length, detected.Count);
    }

    [Fact]
    public void MovieNumberExtractorPreservesPrwfCodeAndRecognizesRestoredAsAiCracked()
    {
        var rulesPath = Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json");
        var extractor = new MovieNumberExtractor(rulesPath);
        MovieNumberExtractionResult result = extractor.Extract("PRWF-017_restored.mp4");
        Assert.Equal("PRWF-017", result.NormalizedNumber);
        Assert.Contains("AiCrackedSuffix", result.MatchedRule);
    }

    [Fact]
    public async Task FilenameSuffixBackfillReusesCanonicalCategoryAndAttachesCustomTags()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-104','t',0,0,'pending','Test',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,'/m/SONE-104-UC.mp4','/m/sone-104-uc.mp4','SONE-104-UC.mp4',10,'Video','Local',1,'Present',$at,$at)", ("$at", at));
        }

        FilenameSuffixBackfillResult result = await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);
        Assert.Equal(1, result.UpdatedMovies);
        Assert.True(result.TagsAdded >= 2);

        await using var verify = new SqliteConnection($"Data Source={Database}");
        await verify.OpenAsync();
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM TagCategories WHERE Name='马赛克'"));
        Assert.Equal(0, await ScalarAsync(verify, "SELECT COUNT(*) FROM TagCategories WHERE Name IN ('骑兵 / 步兵','骑兵/步兵')"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='无码' AND t.Source='User'"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='字幕' AND t.Source='User'"));
    }

    [Fact]
    public async Task LegacyCavalryInfantryCategoryMigratesToMosaicPreservingTagsAndMovies()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        long legacyId;
        int legacySortOrder;
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            legacyId = await ScalarAsync(db, "SELECT Id FROM TagCategories WHERE Name='骑兵 / 步兵'");
            legacySortOrder = (int)await ScalarAsync(db, $"SELECT SortOrder FROM TagCategories WHERE Id={legacyId}");
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'PRWF-017','t',0,0,'pending','Test',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO TagCategories(Id,Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES(11,'骑兵/步兵','骑兵/步兵',6,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(101,'无码','无码','User',$legacy,$at,$at),(102,'AI-破解','ai-破解','User',11,$at,$at)", ("$legacy", legacyId), ("$at", at));
            await ExecuteAsync(db, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,101,$at),(1,102,$at)", ("$at", at));
        }

        IReadOnlyList<TagCategoryDto> groups = await new TagCatalogService(Database).ReadGroupsAsync();
        TagCategoryDto mosaic = Assert.Single(groups, c => c.Name == "马赛克");
        Assert.Equal(legacyId, mosaic.Id);
        Assert.Equal(legacySortOrder, mosaic.SortOrder);
        Assert.Contains(mosaic.Tags, t => t.Name == "无码");
        Assert.Contains(mosaic.Tags, t => t.Name == "AI-破解");
        Assert.DoesNotContain(groups, c => c.Name is "骑兵 / 步兵" or "骑兵/步兵");

        // Case B: already-existing 马赛克 plus legacy 骑兵 / 步兵 merges cleanly into 马赛克
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecuteAsync(db, "INSERT INTO TagCategories(Id,Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES(12,'骑兵 / 步兵','骑兵 / 步兵',7,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(103,'有码','有码','User',12,$at,$at)", ("$at", at));
        }
        IReadOnlyList<TagCategoryDto> mergedGroups = await new TagCatalogService(Database).ReadGroupsAsync();
        TagCategoryDto mergedMosaic = Assert.Single(mergedGroups, c => c.Name == "马赛克");
        Assert.Equal(legacyId, mergedMosaic.Id);
        Assert.Contains(mergedMosaic.Tags, t => t.Name == "有码");
        Assert.DoesNotContain(mergedGroups, c => c.Name == "骑兵 / 步兵");
    }

    [Fact]
    public async Task ReorderCategoryTagsAsync_PersistsCustomOrderAndRejectsSystemCategory()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = new SqliteConnection($"Data Source={Database}"))
        {
            await db.OpenAsync();
            await ExecuteAsync(db,
                "INSERT INTO TagCategories(Id,Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt) VALUES(21,'自定义排序组','自定义排序组',9,0,$at,$at)",
                ("$at", at));
            await ExecuteAsync(db,
                "INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(301,'标签甲','标签甲','User',21,$at,$at),(302,'标签乙','标签乙','User',21,$at,$at),(303,'标签丙','标签丙','User',21,$at,$at)",
                ("$at", at));
        }

        var catalog = new TagCatalogService(Database);
        await catalog.ReorderCategoryTagsAsync(21, new([303L, 301L, 302L]));
        IReadOnlyList<TagCategoryDto> groups = await catalog.ReadGroupsAsync();
        TagCategoryDto category = Assert.Single(groups, c => c.Id == 21);
        Assert.Equal([303L, 301L, 302L], category.Tags.Select(t => t.Id).ToArray());

        TagCategoryDto ratingCat = Assert.Single(groups, c => c.IsSystem);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            catalog.ReorderCategoryTagsAsync(ratingCat.Id, new([301L])));
    }

    // #4: Proxy LAN bypass for BOTH Manual and System modes
    [Theory]
    [InlineData("http://192.168.10.21:5800/api/movies", true)]
    [InlineData("http://192.168.10.21:5801/v1/actors/search", true)]
    [InlineData("http://127.0.0.1:8080/", true)]
    [InlineData("http://amane-official:8000/", true)]
    [InlineData("http://metatube-official:8080/", true)]
    [InlineData("https://www.javbus.com/SONE-104", false)]
    [InlineData("https://pics.dmm.co.jp/mono/movie/adult/sone104/sone104pl.jpg", false)]
    public void ProviderHttpClientsBypassesLanAndContainerHostsEvenInManualMode(string endpoint, bool expectedBypass)
    {
        var manual = new ProviderNetworkSettingsDto("Manual", "http://nas-public-xray:17890", "", "");
        ProviderNetworkSettingsDto effective = ProviderHttpClients.ForEndpoint(endpoint, manual);
        if (expectedBypass)
            Assert.Equal("Direct", effective.ProxyMode);
        else
            Assert.Equal("Manual", effective.ProxyMode);
    }

    // #3: Provider Playground filters out MDC-NG & Mock and serializes enums as strings
    [Fact]
    public async Task ProviderPlaygroundDashboardExcludesRetiredAndMockProvidersAndSerializesStringEnums()
    {
        var settings = new MetadataProviderSettingsService(Database);
        var factory = new SimpleHttpFactory(_ => new(HttpStatusCode.OK));
        var manager = new ProviderManager((IEnumerable<IMetadataProvider>)[
            new AmaneProvider(factory),
            new MetaTubeProvider(factory),
            new JavBusProvider(factory),
        ]);
        var playground = new ProviderPlaygroundService(manager, settings);

        IReadOnlyList<ProviderDashboardItem> dashboard = await playground.DashboardAsync(CancellationToken.None);
        Assert.DoesNotContain(dashboard, item => item.Descriptor.Name.Equals("MDC-NG", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(dashboard, item => item.Descriptor.Name.Equals("Mock", StringComparison.OrdinalIgnoreCase));

        string json = JsonSerializer.Serialize(dashboard);
        Assert.DoesNotContain("\"Status\":0", json);
        Assert.DoesNotContain("\"Status\":1", json);
    }

    // #1: JavBus parser filters placeholder actor avatar images
    [Fact]
    public void JavBusParserSkipsNowPrintingActorAvatarPlaceholders()
    {
        string html = """
            <html><body>
            <h3>TEST-001 Title</h3>
            <div id="star-div">
              <a class="avatar-box" href="/star/a1"><img src="/pics/actress/nowprinting.gif" title="Placeholder Actor" /><span>Placeholder Actor</span></a>
              <a class="avatar-box" href="/star/a2"><img src="/pics/actress/real_a2.jpg" title="Real Actor" /><span>Real Actor</span></a>
            </div>
            </body></html>
            """;
        ProviderMetadata? parsed = JavBusParser.Parse(html, "https://www.javbus.com/TEST-001", "TEST-001");
        Assert.NotNull(parsed);
        ActorImageMetadata only = Assert.Single(parsed!.ActorImages!);
        Assert.Equal("Real Actor", only.Name);
        Assert.Contains("real_a2.jpg", only.ImageUrl);
    }

    // #8: Health check scopes Poster/Fanart/Metadata to Standard libraries; Local/Folder with Screenshot are healthy
    [Fact]
    public async Task SmartOrganizationTreatsLocalAndFolderWithScreenshotsAsHealthyAndExcludesFromRepair()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        string shotPath = Path.Combine(root, "local-shot.png");
        await File.WriteAllBytesAsync(shotPath, CreatePng());

        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Standard','Standard',0,1,0,$at,$at),(2,'Local','Local',0,1,1,$at,$at),(3,'Folder','Local',1,1,2,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'STD-001','Std',0,0,'pending','Test',$at,$at),(2,'','LocalWithShot',0,0,'pending','Test',$at,$at),(3,'','FolderWithShot',0,0,'pending','Test',$at,$at),(4,'','LocalNoShot',0,0,'pending','Test',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,'/s/STD-001.mp4','/s/std-001.mp4','STD-001.mp4',10,'Video','Local',1,'Present',$at,$at),(2,2,'/l/a.mp4','/l/a.mp4','a.mp4',10,'Video','Local',1,'Present',$at,$at),(3,3,'/f/b.mp4','/f/b.mp4','b.mp4',10,'Video','Local',1,'Present',$at,$at),(4,2,'/l/c.mp4','/l/c.mp4','c.mp4',10,'Video','Local',1,'Present',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,IsDerived,ValidationStatus,CreatedAt,UpdatedAt) VALUES(2,'Screenshot',$shot,1,'FFmpeg','Generated',0,1,'Valid',$at,$at),(3,'Screenshot',$shot,1,'FFmpeg','Generated',0,1,'Valid',$at,$at)", ("$shot", shotPath), ("$at", at));
        }

        SmartOrganizationReportDto report = await SmartOrganizationReader.ReadAsync(Database, null, 500, forceRefresh: true);
        // Only movie 1 (Standard) is in metadata (资料不完整)
        Assert.Equal(1, report.Categories.First(c => c.Key == "metadata").Count);
        // Breakdown only counts Standard movie 1 in MissingPoster/MissingFanart/WithNumber; LocalNoShot is MissingLocalCover=1, NoNumber=0!
        Assert.Equal(new SmartImageRepairBreakdownDto(1, 1, 0, 1, 1), report.ImageRepairBreakdown);
        // LocalWithShot (2) & FolderWithShot (3) must have ZERO issues
        Assert.DoesNotContain(report.Issues, i => i.MovieId is 2 or 3);
        // Batch image repair (scraping) must ONLY return Standard movie 1
        long[] repairIds = await SmartOrganizationReader.ReadImageIssueIdsAsync(Database);
        Assert.Equal([1L], repairIds);
    }

    // #2: Health check full schedule supersedes incremental when both due
    [Fact]
    public async Task UnifiedSchedulerSkipsIncrementalHealthCheckWhenFullHealthCheckIsAlsoDue()
    {
        var store = new AutomationPlanStore(Database);
        await store.EnsureBuiltInPlansAsync();
        AutomationPlan healthPlan = Assert.Single(await store.ReadPlansAsync(), p => p.PlanKey == AutomationSchedulerCore.HealthCheckPlanKey);
        await store.SetPlanEnabledAsync(healthPlan.Id, true);
        foreach (var s in healthPlan.Schedules)
            await store.SetScheduleAsync(s.Id, new(true, "daily", null, "00:00", 127));

        var executed = new List<string>();
        var scheduler = new UnifiedAutomationScheduler(store);
        scheduler.RegisterHandler("HealthCheck", (plan, schedule, _) => {
            executed.Add(schedule.ScheduleKey);
            return Task.FromResult<long?>(null);
        });

        await scheduler.RunOnceAsync();
        Assert.Equal(["full"], executed);
    }

    [Fact]
    public async Task SmartMissingScreenshotBackfillChecksFfmpegAndEnqueuesTargetMoviesAndOrphanSummaryTracksMissingAndReferenced()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Local','Local',0,1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','No Shot 1',0,0,'pending','Test',$at,$at),(2,'','No Shot 2',0,0,'pending','Test',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,'/l/1.mp4','/l/1.mp4','1.mp4',10,'Video','Local',1,'Present',$at,$at),(2,1,'/l/2.mp4','/l/2.mp4','2.mp4',10,'Video','Local',1,'Present',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,CompletedAt,UpdatedAt) VALUES(50,'OrphanResourceScan','Completed',$at,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,Path,PathKey,Classification,Size,UpdatedAt) VALUES(1,99,'Poster','/p/m.jpg','/p/m.jpg','Missing',100,$at),(2,1,'Poster','/p/r.jpg','/p/r.jpg','Referenced',100,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO OrphanResourceScanItems(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket) VALUES(50,1,'Missing','missing',100,'t1'),(50,2,'Referenced','referenced',100,'t2')");
            await ExecuteAsync(db, "UPDATE OrphanResourceScan SET Status='Completed',CompletedTaskId=50,Total=2 WHERE Id=1");
        }

        var safeDelete = new SafeDeleteWorkflowService(Database, new ProductWriter(Database), new TaskLogService(Database));
        OrphanResourceSummary summary = await safeDelete.OrphanSummaryAsync();
        Assert.Equal(1, summary.Missing);
        Assert.Equal(1, summary.Referenced);

        var pathResolver = new MediaStoragePathResolver(Database, root);
        var imageWorkflow = new ImageWorkflowService(Database, Path.Combine(root, "MediaStorage"), pathResolver);
        await using var logs = new TaskLogService(Database);
        var gen = new ImageGenerationTaskService(Database, pathResolver, imageWorkflow, logs, new FfmpegLocator(Database, root));

        var ffmpegSettings = new FfmpegPluginSettingsService(Database);
        await ffmpegSettings.SaveAsync((await ffmpegSettings.ReadAsync()) with { Enabled = false });
        await Assert.ThrowsAsync<InvalidOperationException>(() => gen.EnqueueSmartMissingScreenshotsAsync([1, 2]));

        await ffmpegSettings.SaveAsync((await ffmpegSettings.ReadAsync()) with { Enabled = true });
        SmartScreenshotBackfillResult launched = await gen.EnqueueSmartMissingScreenshotsAsync([1, 2]);
        Assert.Equal(2, launched.Created);
        Assert.Equal(0, launched.Skipped);

        // Second call detects already-queued tasks cleanly.
        SmartScreenshotBackfillResult second = await gen.EnqueueSmartMissingScreenshotsAsync([1, 2]);
        Assert.Equal(0, second.Created);
        Assert.Equal(2, second.Skipped);
    }

    private static byte[] CreatePng()
    {
        using var bmp = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bmp);
        canvas.Clear(SKColors.CornflowerBlue);
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 90);
        return data.ToArray();
    }

    private static async Task ExecuteAsync(SqliteConnection db, string sql, params (string, object)[] values)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in values) cmd.Parameters.AddWithValue(k, v);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqliteConnection db, string sql)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private sealed class SimpleHttpFactory(Func<HttpRequestMessage, HttpResponseMessage> handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new SimpleHandler(handler));
    }

    private sealed class SimpleHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(handler(request));
    }
}

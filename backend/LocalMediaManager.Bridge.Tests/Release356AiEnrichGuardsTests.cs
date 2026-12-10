using System.Net;
using System.Text;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release356AiEnrichGuardsTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r356-ai-guards-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public Release356AiEnrichGuardsTests()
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
        public List<string> RequestUrls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : null;
            return responder(request, CallCount, body);
        }
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage HtmlResponse(string html) =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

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
        string originalTitle = "",
        string fileName = "sample.mp4")
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        string now = "2026-12-09T08:00:00Z";
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Libraries(Name, LibraryType, CreatedAt, UpdatedAt)
            SELECT 'Main', 'Standard', $at, $at
             WHERE NOT EXISTS (SELECT 1 FROM Libraries WHERE Name='Main');
            INSERT INTO Movies(Code, Title, OriginalTitle, Description, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
            VALUES($code, $title, $orig, $desc, 1, 'done', $at, $at, $at);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$orig", originalTitle);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$at", now);
        long movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

        string videoPath = Path.Combine(root, "videos", fileName);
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
        fCmd.Parameters.AddWithValue("$name", fileName);
        fCmd.Parameters.AddWithValue("$ext", Path.GetExtension(fileName));
        fCmd.Parameters.AddWithValue("$at", now);
        await fCmd.ExecuteNonQueryAsync();
        return movieId;
    }

    private async Task<long> SeedUserTagAsync(string categoryName, string tagName)
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO TagCategories(Name, NormalizedName, SortOrder, IsSystem, CreatedAt, UpdatedAt)
            VALUES($c, $c, 1, 0, '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z');
            INSERT OR IGNORE INTO Tags(Name, NormalizedName, Source, CategoryId, CreatedAt, UpdatedAt)
            SELECT $t, $t, 'User', Id, '2026-12-09T00:00:00Z', '2026-12-09T00:00:00Z'
              FROM TagCategories WHERE Name=$c LIMIT 1;
            SELECT Id FROM Tags WHERE Name=$t LIMIT 1;
            """;
        cmd.Parameters.AddWithValue("$c", categoryName);
        cmd.Parameters.AddWithValue("$t", tagName);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task PreviewMovieEnrich_LowConfidenceMissingFieldsDefaultSelected_ExistingForeignTitleNotDefaultSelected()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r356-low-confidence",
            Model: "grok-4"));

        long movieId = await SeedMovieAsync(
            "C-2258",
            "C-2258 日本語の既存タイトル",
            description: "既存の説明文",
            fileName: "C-2258.mp4");
        long tagId = await SeedUserTagAsync("剧情", "测试剧情标签");

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {"choices":[{"message":{"content":"{\"code\":\"C-2258\",\"title\":\"C-2258 中文翻译片名\",\"originalTitle\":\"C-2258 日本語原标题\",\"releaseDate\":\"\",\"studio\":\"\",\"director\":\"\",\"series\":\"\",\"description\":\"\",\"actors\":[\"测试演员\"],\"suggestedTags\":[\"测试剧情标签\"],\"confidence\":0.45,\"notes\":\"低置信度\",\"sources\":[]}"}}]}
            """));

        var service = new AiMetadataService(
            Database,
            new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root));

        AiMovieEnrichPreviewDto preview = await service.PreviewMovieEnrichAsync(movieId);

        AiEnrichFieldDto title = Assert.Single(preview.Fields, f => f.Key == "title");
        Assert.False(title.IsMissing);
        Assert.False(title.DefaultSelected);
        Assert.Equal("C-2258 日本語の既存タイトル", title.CurrentValue);
        Assert.Equal("C-2258 中文翻译片名", title.SuggestedValue);

        AiEnrichFieldDto originalTitle = Assert.Single(preview.Fields, f => f.Key == "originalTitle");
        Assert.True(originalTitle.IsMissing);
        Assert.True(originalTitle.DefaultSelected);
        Assert.Equal("C-2258 日本語原标题", originalTitle.SuggestedValue);

        Assert.True(preview.Actors.DefaultSelectMissingActors);
        Assert.Contains("测试演员", preview.Actors.MissingActors);

        // Tags only carry AlreadyAssigned; they are never auto-selected by the preview.
        AiTagSuggestionDto tag = Assert.Single(preview.Tags);
        Assert.Equal(tagId, tag.Id);
        Assert.Equal("测试剧情标签", tag.Name);
        Assert.False(tag.AlreadyAssigned);
    }

    [Fact]
    public async Task ShortCode_C2258_BlocksEcommerceSearchAndProductPages_AndDoesNotForceFillRejectedGenericPage()
    {
        var multi = new HashSet<string>(["Title", "Description", "Actors"], StringComparer.OrdinalIgnoreCase);
        string shortCodeQuery = Crawl4AiWebEnrichService.BuildSearchQuery("C-2258", multi);
        Assert.Contains("AV", shortCodeQuery);
        Assert.Contains("動画", shortCodeQuery);
        Assert.Equal("259LUXU-714", Crawl4AiWebEnrichService.BuildSearchQuery("259LUXU-714", multi));

        Crawl4AiSearchRow[] ranked = Crawl4AiWebEnrichService.RankSearchRows(
        [
            new("https://shopping.yahoo.co.jp/item/c-2258", "C-2258 商品", "送料無料", "shopping.yahoo.co.jp"),
            new("https://apparel.example/c-2258", "C-2258 レザーシューズ", "牛革 ヒール高さ レザーソール スニーカー サイズ：24.0cm", "apparel.example"),
            new("https://boutique-select.example/item/c-2258", "品番 C-2258 chausser レザーシューズ", "商品番号 C-2258 送料無料 税込 メーカー：chausser", "boutique-select.example"),
            new("https://source.test/c-2258", "C-2258 作品", "出演女優 収録時間", "source.test"),
        ], "C-2258");
        Assert.DoesNotContain(ranked, r => r.Url.Contains("shopping.yahoo.co.jp", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ranked, r => r.Url.Contains("apparel.example", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(ranked, r => r.Url.Contains("boutique-select.example", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ranked, r => r.Url == "https://source.test/c-2258");

        string shoeHtml = """
            <!doctype html><html><head>
            <title>C-2258 レザーシューズ</title>
            <meta property="og:image" content="https://cdn.chausser.net/c-2258.jpg" />
            <script type="application/ld+json">{"@context":"https://schema.org","@type":"Product","name":"C-2258 レザーシューズ","image":"https://cdn.chausser.net/c-2258.jpg"}</script>
            </head><body>
            <h1>C-2258 レザーシューズ</h1>
            <p>牛革を使用したレザーシューズです。</p>
            <p>ヒール高さ 3cm、サイズ：24.0cm</p>
            </body></html>
            """;
        string boutiqueShoeHtml = """
            <!doctype html><html><head>
            <title>品番 C-2258 chausser レザーシューズ</title>
            <meta property="og:image" content="https://cdn.boutique-select.example/c-2258.jpg" />
            <script type="application/ld+json">{"@context":"https://schema.org","@type":"Product","name":"C-2258 chausser"}</script>
            </head><body>
            <h1>品番 C-2258 chausser レザーシューズ</h1>
            <table>
              <tr><th>品番</th><td>C-2258</td></tr>
              <tr><th>メーカー</th><td>chausser</td></tr>
            </table>
            <p>商品番号：C-2258 / 電話番号：03-0000-0000</p>
            <p>牛革・ヒール高さ 1.5cm・サイズ感：ウィズ/E</p>
            </body></html>
            """;
        var shoeHandler = new MockHandler((req, _, _) => req.RequestUri!.AbsoluteUri switch
        {
            "https://chausser.net/item/c-2258" => HtmlResponse(shoeHtml),
            "https://boutique-select.example/item/c-2258" => HtmlResponse(boutiqueShoeHtml),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        var shoeClient = new FreeWebEnrichClient((_, _) => new HttpClient(shoeHandler, false), (_, _) => Task.CompletedTask);
        FreeHtmlPageOutcome shoeOutcome = await shoeClient.FetchAndParseHtmlPageAsync(
            "https://chausser.net/item/c-2258", "C-2258", null, CancellationToken.None);
        Assert.Equal(FreeHtmlPageStatus.WrongCode, shoeOutcome.Status);
        FreeHtmlPageOutcome boutiqueOutcome = await shoeClient.FetchAndParseHtmlPageAsync(
            "https://boutique-select.example/item/c-2258", "C-2258", null, CancellationToken.None);
        Assert.Equal(FreeHtmlPageStatus.WrongCode, boutiqueOutcome.Status);

        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-r356-short-code",
            Model: "grok-4"));

        long movieId = await SeedMovieAsync(
            "C-2258",
            "C-2258 日本語タイトル",
            description: "",
            fileName: "C-2258-preview.mp4");

        string searchHtml = """
            <!doctype html><html><body>
            <div class="result">
            <a class="result__a" href="https://blog.unknown.example/c-2258">C-2258 一般ブログ記事</a>
            <a class="result__snippet">C-2258 についての一般的なブログ記事です。</a>
            </div>
            </body></html>
            """;
        string genericHtml = """
            <!doctype html><html><head>
            <title>C-2258 一般ブログ記事</title>
            <meta property="og:image" content="https://cdn.unknown.example/c-2258-cover.jpg" />
            <meta property="og:description" content="これは一般的なブログ記事の説明です。" />
            </head><body>
            <h1>C-2258 一般ブログ記事</h1>
            <p>このページは映像作品とは関係のない一般的な読み物です。</p>
            </body></html>
            """;
        var freeHandler = new MockHandler((req, _, _) =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            if (req.RequestUri.Host.Contains("duckduckgo.com", StringComparison.OrdinalIgnoreCase))
                return HtmlResponse(searchHtml);
            if (url == "https://blog.unknown.example/c-2258")
                return HtmlResponse(genericHtml);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {"choices":[{"message":{"content":"{\"code\":\"C-2258\",\"title\":\"C-2258 中文标题\",\"originalTitle\":\"\",\"releaseDate\":\"\",\"studio\":\"\",\"director\":\"\",\"series\":\"\",\"description\":\"\",\"actors\":[],\"suggestedTags\":[],\"confidence\":0.45,\"notes\":\"低置信度\",\"sources\":[]}"}}]}
            """));

        var freeClient = new FreeWebEnrichClient((_, _) => new HttpClient(freeHandler, false), (_, _) => Task.CompletedTask);
        var service = new AiMetadataService(
            Database,
            new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root),
            freeWebClient: freeClient);

        AiMovieEnrichPreviewDto preview = await service.PreviewMovieEnrichAsync(movieId);

        AiEnrichFieldDto description = Assert.Single(preview.Fields, f => f.Key == "description");
        Assert.Equal("", description.CurrentValue);
        Assert.Equal("", description.SuggestedValue);

        Assert.DoesNotContain(preview.Sources, s => s.Url.Contains("blog.unknown.example", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(preview.Images ?? [], image =>
            image.Url.Contains("cdn.unknown.example", StringComparison.OrdinalIgnoreCase)
            || image.SourceUrl.Contains("blog.unknown.example", StringComparison.OrdinalIgnoreCase));

        Assert.Contains(freeHandler.RequestUrls, url => url == "https://blog.unknown.example/c-2258");
    }

    [Fact]
    public async Task NormalMediaPage_StillPassesWithHasMediaContext()
    {
        string html = """
            <!doctype html><html><head>
            <title>SSIS-777 公式作品ページ</title>
            <meta property="og:image" content="https://cdn.media.test/ssis-777.jpg" />
            </head><body>
            <h1>SSIS-777</h1>
            <p>出演女優：三上悠亜</p>
            <p>収録時間：120分</p>
            </body></html>
            """;
        var handler = new MockHandler((_, _, _) => HtmlResponse(html));
        var client = new FreeWebEnrichClient((_, _) => new HttpClient(handler, false), (_, _) => Task.CompletedTask);

        FreeHtmlPageOutcome outcome = await client.FetchAndParseHtmlPageAsync(
            "https://media.example/ssis-777", "SSIS-777", null, CancellationToken.None);

        Assert.Equal(FreeHtmlPageStatus.Ok, outcome.Status);
        Assert.True(outcome.HasMediaContext);
        Assert.NotNull(outcome.Data);
        Assert.Equal("https://cdn.media.test/ssis-777.jpg", outcome.Data!.PosterUrl);
    }
}

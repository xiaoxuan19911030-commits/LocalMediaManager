using System.Net;
using System.Text;
using System.Text.Json;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release349AiProviderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r349-ai-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string LegacyDb => Path.Combine(root, "data", "legacy-unused.sqlite");

    public Release349AiProviderTests()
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
        public List<string?> RequestBodies { get; } = [];
        public List<string> RequestUrls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUrls.Add(request.RequestUri?.ToString() ?? string.Empty);
            string? body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false)
                : null;
            RequestBodies.Add(body);
            return responder(request, CallCount, body);
        }
    }

    private sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static HttpResponseMessage JsonResponse(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private async Task ConfigureAiSettingsAsync(AiProviderSettingsDto ai)
    {
        var metadata = new MetadataProviderSettingsService(Database);
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
        await MetadataProviderSettingsService.StoreAiProviderAsync(conn, tx, MetadataProviderSettingsService.NormalizeAiProvider(ai));
        await tx.CommitAsync();
    }

    private async Task<long> SeedSampleMovieAsync(
        string code = "ABC-123",
        string title = "Old Title",
        string originalTitle = "",
        string description = "",
        string fileName = "ABC-123-full.mp4",
        string libraryType = "Standard")
    {
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        string now = "2026-12-08T08:00:00Z";
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Libraries(Name, LibraryType, CreatedAt, UpdatedAt)
            SELECT 'Main', $libType, $at, $at
             WHERE NOT EXISTS (SELECT 1 FROM Libraries WHERE Name='Main');
            INSERT INTO Movies(Code, Title, OriginalTitle, Description, IsScraped, ScrapeStatus, CreatedAt, UpdatedAt, ImportedAt)
            VALUES($code, $title, $orig, $desc, 1, 'done', $at, $at, $at);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$libType", libraryType);
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$title", title);
        cmd.Parameters.AddWithValue("$orig", originalTitle);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$at", now);
        long movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

        string videoPath = Path.Combine(root, fileName);
        File.WriteAllBytes(videoPath, [1, 2, 3, 4]);
        await using var fCmd = conn.CreateCommand();
        fCmd.CommandText = """
            INSERT INTO MediaFiles(MovieId, LibraryId, FilePath, NormalizedPath, FileName, Extension, FileSize, MediaType, SourceType, IsPrimary, ExistsState, DurationSeconds, ResolutionWidth, ResolutionHeight, LastSeenAt, CreatedAt, UpdatedAt)
            SELECT $m, Id, $path, lower($path), $name, $ext, 2048, 'Video', $libType, 1, 'Present', 3600, 1920, 1080, $at, $at, $at
              FROM Libraries WHERE Name='Main' LIMIT 1;
            """;
        fCmd.Parameters.AddWithValue("$m", movieId);
        fCmd.Parameters.AddWithValue("$path", videoPath);
        fCmd.Parameters.AddWithValue("$name", fileName);
        fCmd.Parameters.AddWithValue("$ext", Path.GetExtension(fileName));
        fCmd.Parameters.AddWithValue("$libType", libraryType);
        fCmd.Parameters.AddWithValue("$at", now);
        await fCmd.ExecuteNonQueryAsync();
        return movieId;
    }

    [Fact]
    public async Task SettingsSaveCoordinator_SavesAiProviderPreservesKeyAndClamps()
    {
        var metadata = new MetadataProviderSettingsService(Database);
        var coordinator = new SettingsSaveCoordinator(
            Database,
            root,
            LegacyDb,
            metadata,
            new NfoService(Database, new MediaStoragePathResolver(Database, root)),
            new PlaybackSettingsService(Database, LegacyDb));

        UnifiedSettingsDto initial = await coordinator.ReadAsync();
        Assert.NotNull(initial.AiProvider);
        Assert.False(initial.AiProvider!.Enabled);
        Directory.CreateDirectory(initial.MediaStorage.RootPath);

        UnifiedSettingsDto update1 = initial with
        {
            AiProvider = new AiProviderSettingsDto(
                Enabled: true,
                BaseUrl: "https://relay.example.com/",
                ApiKey: "sk-secret-key-9876",
                Model: "grok-4",
                ProtocolMode: "RESPONSES",
                EnableWebSearch: true,
                TimeoutSeconds: 999,
                UseProxy: false,
                AllowVisionLookup: true,
                PreferForWebEnrich: true,
                PreferForRenameShortening: true,
                PreferForNumberGuess: true,
                PreferForActorProfile: false,
                PreferForCandidateMatch: true,
                ApiKeyUpdateRequested: true)
        };
        UnifiedSettingsSaveResult save1 = await coordinator.SaveAsync(update1);
        Assert.Contains("aiProvider", save1.ChangedFields);
        Assert.Equal("https://relay.example.com", save1.Settings.AiProvider!.BaseUrl);
        Assert.Equal("responses", save1.Settings.AiProvider.ProtocolMode);
        Assert.Equal(300, save1.Settings.AiProvider.TimeoutSeconds);
        Assert.False(save1.Settings.AiProvider.ApiKeyUpdateRequested);
        Assert.True(save1.Settings.AiProvider.AllowVisionLookup);

        // Saving again with empty ApiKey and ApiKeyUpdateRequested=false MUST preserve existing key
        UnifiedSettingsDto update2 = save1.Settings with
        {
            AiProvider = save1.Settings.AiProvider with
            {
                ApiKey = "",
                ApiKeyUpdateRequested = false,
                TimeoutSeconds = 90,
            }
        };
        UnifiedSettingsSaveResult save2 = await coordinator.SaveAsync(update2);
        Assert.Equal("sk-secret-key-9876", save2.Settings.AiProvider!.ApiKey);

        // Explicit clear with ApiKeyUpdateRequested=true clears the key
        UnifiedSettingsDto update3 = save2.Settings with
        {
            AiProvider = save2.Settings.AiProvider with
            {
                ApiKey = "",
                ApiKeyUpdateRequested = true,
            }
        };
        UnifiedSettingsSaveResult save3 = await coordinator.SaveAsync(update3);
        Assert.Equal("", save3.Settings.AiProvider!.ApiKey);
    }

    [Fact]
    public void AiProviderClient_ResolveEndpointUrl_And_ExtractJsonObject()
    {
        Assert.Equal("https://api.x.ai/v1/chat/completions", AiProviderClient.ResolveEndpointUrl("https://api.x.ai/v1", "chat/completions"));
        Assert.Equal("https://api.x.ai/v1/chat/completions", AiProviderClient.ResolveEndpointUrl("https://api.x.ai/v1/", "chat/completions"));
        Assert.Equal("https://relay.example.com/v1/chat/completions", AiProviderClient.ResolveEndpointUrl("https://relay.example.com/", "chat/completions"));
        Assert.Equal("https://relay.example.com/openai/v1/models", AiProviderClient.ResolveEndpointUrl("https://relay.example.com/openai/v1", "models"));

        string fenced = "<think>checking sources...</think>\n```json\n{\"title\":\"你好\",\"code\":\"ABC-123\"}\n```";
        string? extracted = AiProviderClient.ExtractJsonObject(fenced);
        Assert.NotNull(extracted);
        using JsonDocument doc = JsonDocument.Parse(extracted!);
        Assert.Equal("ABC-123", doc.RootElement.GetProperty("code").GetString());
    }

    [Fact]
    public async Task AiProviderClient_ChatRetriesWithoutSearchOn400_ResponsesExtractsCitations_AndRedactsKey()
    {
        var chatHandler = new MockHandler((_, count, body) =>
        {
            if (count == 1)
            {
                Assert.Contains("search_parameters", body);
                return JsonResponse("{\"error\":{\"message\":\"unknown field search_parameters\"}}", HttpStatusCode.BadRequest);
            }
            Assert.DoesNotContain("search_parameters", body);
            return JsonResponse("""
                {
                  "choices": [{
                    "message": { "content": "{\"ok\":true}" }
                  }],
                  "citations": ["https://example.org/item/1"]
                }
                """);
        });

        var chatClient = new AiProviderClient((_, _) => new HttpClient(chatHandler, disposeHandler: false));
        var chatCfg = new AiProviderSettingsDto(true, "https://relay.test", "sk-my-secret-token", "grok-4", "chat_completions", EnableWebSearch: true);
        AiCallResult chatRes = await chatClient.CompleteJsonAsync(chatCfg, null, "sys", "usr", allowWebSearch: true);
        Assert.True(chatRes.Success);
        Assert.Equal(2, chatHandler.CallCount);
        Assert.Single(chatRes.Citations);
        Assert.Equal("https://example.org/item/1", chatRes.Citations[0].Url);

        var respHandler = new MockHandler((_, _, body) =>
        {
            Assert.Contains("web_search", body);
            return JsonResponse("""
                {
                  "output": [{
                    "content": [{
                      "type": "output_text",
                      "text": "{\"code\":\"SSIS-001\"}",
                      "annotations": [{
                        "type": "url_citation",
                        "url_citation": { "title": "Ref Page", "url": "https://ref.test/ssis-001" }
                      }]
                    }]
                  }]
                }
                """);
        });
        var respClient = new AiProviderClient((_, _) => new HttpClient(respHandler, disposeHandler: false));
        var respCfg = chatCfg with { ProtocolMode = "responses" };
        AiCallResult respRes = await respClient.CompleteJsonAsync(respCfg, null, "sys", "usr", allowWebSearch: true);
        Assert.True(respRes.Success);
        Assert.Single(respRes.Citations);
        Assert.Equal("https://ref.test/ssis-001", respRes.Citations[0].Url);

        var errHandler = new MockHandler((_, _, _) =>
            JsonResponse("{\"error\":{\"message\":\"invalid bearer sk-leak-123456\"}}", HttpStatusCode.Unauthorized));
        var errClient = new AiProviderClient((_, _) => new HttpClient(errHandler, disposeHandler: false));
        AiCallResult errRes = await errClient.CompleteJsonAsync(
            chatCfg with { ApiKey = "sk-leak-123456" }, null, "sys", "usr", allowWebSearch: false);
        Assert.False(errRes.Success);
        Assert.DoesNotContain("sk-leak-123456", errRes.ErrorMessage ?? "");
    }

    [Fact]
    public async Task MovieEnrichPreviewAndApply_MapsOnlyExistingTagsAndPreservesUncheckedFields()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://relay.example.com/v1",
            ApiKey: "sk-test-key",
            Model: "grok-4"));

        long movieId = await SeedSampleMovieAsync(
            code: "ABC-123",
            title: "Existing User Title",
            originalTitle: "",
            description: "",
            fileName: "[AdSite.com]ABC-123-very-long-noise-filename.mp4");

        long validTagId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO TagCategories(Name, NormalizedName, SortOrder, IsSystem, CreatedAt, UpdatedAt)
                VALUES('服装', '服装', 1, 0, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                INSERT OR IGNORE INTO Tags(Name, NormalizedName, Source, CategoryId, CreatedAt, UpdatedAt)
                SELECT '丝袜', '丝袜', 'User', Id, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z'
                  FROM TagCategories WHERE Name='服装' LIMIT 1;
                SELECT Id FROM Tags WHERE Name='丝袜' LIMIT 1;
                """;
            validTagId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }

        var handler = new MockHandler((_, _, _) => JsonResponse("""
            {
              "choices": [{
                "message": {
                  "content": "{\"code\":\"ABC-123\",\"title\":\"New Overwrite Title\",\"originalTitle\":\"原文标题\",\"releaseDate\":\"2024-05-01\",\"studio\":\"Moodyz\",\"director\":\"\",\"series\":\"\",\"description\":\"精彩剧情简介\",\"actors\":[\"三上悠亚\"],\"suggestedTags\":[\"丝袜\",\"HallucinatedNonExistentTag\"],\"suggestedShortStem\":\"ABC-123 精简片名\",\"confidence\":0.92,\"notes\":\"高置信度命中\",\"sources\":[{\"title\":\"Source\",\"url\":\"https://info.example.com/abc123\"}]}"
                }
              }]
            }
            """));

        var settingsService = new MetadataProviderSettingsService(Database);
        var resolver = new MediaStoragePathResolver(Database, root);
        var editor = new MovieMetadataEditorService(Database, new NfoService(Database, resolver), new MovieNumberExtractor(Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json")));
        var organizer = new FileOrganizerService(Database, new TaskLogService(Database));
        var service = new AiMetadataService(Database, settingsService, new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root), editor, organizer);

        AiMovieEnrichPreviewDto preview = await service.PreviewMovieEnrichAsync(movieId);
        AiEnrichFieldDto titleField = Assert.Single(preview.Fields, f => f.Key == "title");
        Assert.False(titleField.IsMissing);
        Assert.False(titleField.DefaultSelected);
        AiEnrichFieldDto descField = Assert.Single(preview.Fields, f => f.Key == "description");
        Assert.True(descField.IsMissing);
        Assert.True(descField.DefaultSelected);

        // Hallucinated tag MUST be dropped; only existing '丝袜' appears
        AiTagSuggestionDto tagSuggestion = Assert.Single(preview.Tags);
        Assert.Equal(validTagId, tagSuggestion.Id);
        Assert.Equal("丝袜", tagSuggestion.Name);
        Assert.Null(preview.Rename);

        // Apply only missing description + originalTitle + valid tag, leaving existing title untouched
        AiMovieEnrichApplyResultDto applied = await service.ApplyMovieEnrichAsync(
            movieId,
            new AiMovieEnrichApplyCommand(
                SelectedFields: ["originalTitle", "description", "actors"],
                Values: new Dictionary<string, string>
                {
                    ["originalTitle"] = "原文标题",
                    ["description"] = "精彩剧情简介",
                    ["title"] = "SHOULD_NOT_OVERWRITE",
                },
                Actors: ["三上悠亚"],
                AddTagIds: [validTagId],
                ApplyRename: false));

        Assert.True(applied.Changed);
        Assert.Equal(1, applied.AddedTags);
        MovieMetadataEditorStateDto after = await editor.ReadStateAsync(movieId);
        Assert.Equal("Existing User Title", after.Title);
        Assert.Equal("原文标题", after.OriginalTitle);
        Assert.Equal("精彩剧情简介", after.Description);
        Assert.Contains("丝袜", after.Tags);
        Assert.Contains("三上悠亚", after.Actors);
    }

    [Fact]
    public async Task VisionLookup_RequiresOptIn_ValidatesImages_Resizes2048px_AndDoesNotMutateDb()
    {
        long movieId = await SeedSampleMovieAsync(code: "", title: "Uncoded Clip", fileName: "mystery.mp4");
        long otherMovieId = await SeedSampleMovieAsync(code: "OTHER-1", title: "Other", fileName: "other.mp4");

        string bigImgPath = Path.Combine(root, "big-shot.jpg");
        using (var bmp = new SKBitmap(2048, 1024))
        {
            using (var c = new SKCanvas(bmp)) c.Clear(SKColors.DeepSkyBlue);
            using SKImage img = SKImage.FromBitmap(bmp);
            using SKData d = img.Encode(SKEncodedImageFormat.Jpeg, 90);
            File.WriteAllBytes(bigImgPath, d.ToArray());
        }

        long shotId;
        long foreignShotId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Images(MovieId, ImageType, FilePath, Width, Height, IsPrimary, CreatedAt, UpdatedAt)
                VALUES($m1, 'Screenshot', $p, 2048, 1024, 1, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$m1", movieId);
            cmd.Parameters.AddWithValue("$p", bigImgPath);
            shotId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var fCmd = conn.CreateCommand();
            fCmd.CommandText = """
                INSERT INTO Images(MovieId, ImageType, FilePath, Width, Height, IsPrimary, CreatedAt, UpdatedAt)
                VALUES($m2, 'Screenshot', $p, 2048, 1024, 1, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                SELECT last_insert_rowid();
                """;
            fCmd.Parameters.AddWithValue("$m2", otherMovieId);
            fCmd.Parameters.AddWithValue("$p", bigImgPath);
            foreignShotId = Convert.ToInt64(await fCmd.ExecuteScalarAsync());
        }

        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-vision",
            Model: "grok-4",
            AllowVisionLookup: false));

        var handler = new MockHandler((_, _, body) => JsonResponse("""
            {
              "choices": [{
                "message": {
                  "content": "{\"candidates\":[{\"code\":\"SSIS-888\",\"title\":\"识别片名\",\"actors\":[\"葵司\"],\"confidence\":0.89,\"evidence\":\"画面片头标志\",\"sourceUrl\":\"https://db.example/ssis888\"}],\"notes\":\"视觉匹配\"}"
                }
              }]
            }
            """));

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        // 1. Disabled AllowVisionLookup rejects without hitting HTTP
        await Assert.ThrowsAsync<ArgumentException>(() => service.LookupCodeByVisionAsync(movieId, [shotId]));
        Assert.Equal(0, handler.CallCount);

        // 2. Enable AllowVisionLookup, check foreign / >3 rejections
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-vision",
            Model: "grok-4",
            AllowVisionLookup: true));

        await Assert.ThrowsAsync<ArgumentException>(() => service.LookupCodeByVisionAsync(movieId, [1, 2, 3, 4]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.LookupCodeByVisionAsync(movieId, [foreignShotId]));

        // 3. Valid lookup resizes 2048x1024 -> 1024x512, sends image_url, and leaves Movies.Code empty
        AiVisionLookupResultDto vision = await service.LookupCodeByVisionAsync(movieId, [shotId]);
        Assert.Equal(1, handler.CallCount);
        Assert.Contains("data:image/jpeg;base64,", handler.RequestBodies[0]);
        AiVisionCodeCandidateDto cand = Assert.Single(vision.Candidates);
        Assert.Equal("SSIS-888", cand.Code);

        // Decode sent image from request JSON to verify dimension <= 1024
        using JsonDocument sentDoc = JsonDocument.Parse(handler.RequestBodies[0]!);
        string dataUrl = sentDoc.RootElement.GetProperty("messages")[1].GetProperty("content")[1].GetProperty("image_url").GetProperty("url").GetString()!;
        byte[] rawJpeg = Convert.FromBase64String(dataUrl["data:image/jpeg;base64,".Length..]);
        using SKBitmap decodedSent = SKBitmap.Decode(rawJpeg);
        Assert.True(Math.Max(decodedSent.Width, decodedSent.Height) <= 1024);

        await using var verifyConn = new SqliteConnection($"Data Source={Database}");
        await verifyConn.OpenAsync();
        await using var checkCmd = verifyConn.CreateCommand();
        checkCmd.CommandText = "SELECT COALESCE(Code,'') FROM Movies WHERE Id=$m";
        checkCmd.Parameters.AddWithValue("$m", movieId);
        Assert.Equal("", Convert.ToString(await checkCmd.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task SuggestActorDuplicates_FiltersInvalidIdsAndSingletons()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-actors",
            Model: "grok-4"));

        long id1, id2, id3;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            async Task<long> AddActor(string name)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES($n, lower($n), '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z'); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$n", name);
                return Convert.ToInt64(await cmd.ExecuteScalarAsync());
            }
            id1 = await AddActor("三上悠亜");
            id2 = await AddActor("Yua Mikami");
            id3 = await AddActor("橋本ありな");
        }

        var handler = new MockHandler((_, _, body) =>
        {
            if (body?.Contains("Verify online", StringComparison.Ordinal) == true)
                return JsonResponse($$"""
                    {
                      "choices": [{
                        "message": {
                          "content": "{\"verified\":true,\"confidence\":0.99,\"recommendedPrimaryId\":{{id1}},\"targetName\":\"三上悠亜\",\"reason\":\"官方资料确认同一人\"}"
                        }
                      }]
                    }
                    """);
            return JsonResponse($$"""
                {
                  "choices": [{
                    "message": {
                      "content": "{\"groups\":[{\"actorIds\":[{{id1}},{{id2}},999999],\"recommendedPrimaryId\":{{id1}},\"targetName\":\"三上悠亜\",\"confidence\":0.96,\"reason\":\"日英同人译名\"},{\"actorIds\":[{{id3}}],\"recommendedPrimaryId\":{{id3}},\"targetName\":\"橋本ありな\",\"confidence\":0.95,\"reason\":\"单条应被过滤\"}]}"
                    }
                  }]
                }
                """);
        });

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        AiActorDuplicateSuggestionResultDto result = await service.SuggestActorDuplicatesAsync();
        AiActorDuplicateGroupSuggestionDto grp = Assert.Single(result.Groups);
        Assert.Equal(id1, grp.RecommendedPrimaryId);
        Assert.Equal(2, grp.Actors.Count);
        Assert.DoesNotContain(grp.Actors, a => a.ActorId == 999999);
    }

    [Fact]
    public async Task SuggestActorDuplicates_SupportsKnowledgeVerificationAndRetriesTransient503()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-actors-knowledge",
            Model: "grok-4",
            EnableWebSearch: false));

        long id1, id2, id3, id4;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            async Task<long> AddActor(string name)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES($n, lower($n), '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z'); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$n", name);
                return Convert.ToInt64(await cmd.ExecuteScalarAsync());
            }
            id1 = await AddActor("三上悠亜");
            id2 = await AddActor("Yua Mikami");
            id3 = await AddActor("葵司");
            id4 = await AddActor("葵つかさ");
        }

        var handler = new MockHandler((_, call, body) =>
        {
            if (call == 1)
                return JsonResponse("""{"error":{"message":"ServiceUnavailable"}}""", HttpStatusCode.ServiceUnavailable);
            if (body?.Contains("Verify online", StringComparison.Ordinal) == true)
                return JsonResponse($$"""
                    {
                      "choices": [{
                        "message": {
                          "content": "{\"results\":[{\"groupIndex\":0,\"verified\":true,\"verificationMode\":\"knowledge\",\"confidence\":0.92,\"recommendedPrimaryId\":{{id1}},\"targetName\":\"三上悠亜\",\"reason\":\"公认日英罗马音同一人\"},{\"groupIndex\":1,\"verified\":false,\"verificationMode\":\"knowledge\",\"confidence\":0.95,\"reason\":\"仅同姓，无法确认\"}]}"
                        }
                      }]
                    }
                    """);
            return JsonResponse($$"""
                {
                  "choices": [{
                    "message": {
                      "content": "{\"groups\":[{\"actorIds\":[{{id1}},{{id2}}],\"recommendedPrimaryId\":{{id1}},\"targetName\":\"三上悠亜\",\"confidence\":0.96,\"reason\":\"日英同人译名\"},{\"actorIds\":[{{id3}},{{id4}}],\"recommendedPrimaryId\":{{id3}},\"targetName\":\"葵司\",\"confidence\":0.95,\"reason\":\"疑似同姓\"}]}"
                    }
                  }]
                }
                """);
        });

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        AiActorDuplicateSuggestionResultDto result = await service.SuggestActorDuplicatesAsync();

        Assert.Equal(3, handler.CallCount);
        string verifyBody = Assert.Single(handler.RequestBodies, body => body?.Contains("Verify online", StringComparison.Ordinal) == true)!;
        Assert.Contains("[groupIndex=1]", verifyBody);

        AiActorDuplicateGroupSuggestionDto group = Assert.Single(result.Groups);
        Assert.Equal(id1, group.RecommendedPrimaryId);
        Assert.Equal(2, group.Actors.Count);
        Assert.Equal(0.92, group.Confidence, 3);
        Assert.StartsWith("模型知识核验", group.Reason);
    }

    [Fact]
    public async Task AiActorDuplicateTaskService_PreservesPartialResultsAndFailedTaskSnapshot()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-task-partial",
            Model: "grok-4"));

        long id1, id2;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            async Task<long> AddActor(string name)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES($n, lower($n), '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z'); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$n", name);
                return Convert.ToInt64(await cmd.ExecuteScalarAsync());
            }
            id1 = await AddActor("三上悠亜");
            id2 = await AddActor("Yua Mikami");
        }

        var partial = new AiActorDuplicateSuggestionResultDto(
            "grok-4",
            40,
            [
                new(
                    id1,
                    "三上悠亜",
                    0.92,
                    "模型知识核验（请人工确认）：日英罗马音同一人",
                    [
                        new(id1, "三上悠亜", null, 2),
                        new(id2, "Yua Mikami", null, 1),
                    ])
            ],
            1234,
            200,
            0,
            40,
            true);
        string partialJson = JsonSerializer.Serialize(partial, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var olderCompleted = new AiActorDuplicateSuggestionResultDto(
            "grok-4",
            200,
            [
                new(
                    id1,
                    "旧结果",
                    0.99,
                    "旧任务结果",
                    [
                        new(id1, "三上悠亜", null, 2),
                        new(id2, "Yua Mikami", null, 1),
                    ])
            ],
            999,
            200,
            0,
            200,
            false);
        string olderCompletedJson = JsonSerializer.Serialize(olderCompleted, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        string at = DateTimeOffset.UtcNow.ToString("O");
        string olderAt = DateTimeOffset.UtcNow.AddHours(-1).ToString("O");
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,ResultJson,ResultSummary,ErrorMessage,CreatedAt,UpdatedAt,CompletedAt)
                VALUES('AiActorDuplicateScan','Completed','Completed',100,200,200,$olderResult,'旧任务已完成。','',$olderAt,$olderAt,$olderAt);
                INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,ResultJson,ResultSummary,ErrorMessage,CreatedAt,UpdatedAt,CompletedAt)
                VALUES('AiActorDuplicateScan','Failed','Failed',20,200,40,$result,'已检视 40/200 位演员，已复核 1 组疑似重复。','中转站暂时不可用（HTTP 503）',$at,$at,$at);
                """;
            cmd.Parameters.AddWithValue("$olderResult", olderCompletedJson);
            cmd.Parameters.AddWithValue("$olderAt", olderAt);
            cmd.Parameters.AddWithValue("$result", partialJson);
            cmd.Parameters.AddWithValue("$at", at);
            await cmd.ExecuteNonQueryAsync();
        }

        var handler = new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var service = new AiActorDuplicateTaskService(
            Database,
            new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
                new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root)),
            new TaskLogService(Database));

        AiActorDuplicateLatestStateDto state = await service.GetLatestResultAsync(CancellationToken.None);

        Assert.Null(state.ActiveTask);
        Assert.NotNull(state.LatestFinishedTask);
        Assert.Equal("Failed", state.LatestFinishedTask!.Status);
        Assert.Contains("503", state.LatestFinishedTask.ErrorMessage ?? string.Empty);
        Assert.Equal(40, state.LatestFinishedTask.ProgressCurrent);
        Assert.Equal(200, state.LatestFinishedTask.ProgressTotal);
        Assert.NotNull(state.LatestCompletedAt);
        Assert.NotNull(state.Result);
        AiActorDuplicateGroupSuggestionDto group = Assert.Single(state.Result!.Groups);
        Assert.Equal(2, group.Actors.Count);
        Assert.Equal("三上悠亜", group.TargetName);
    }

    [Fact]
    public async Task TryPickBestCandidateIndex_And_TryShortenStem_WorkAndCache()
    {
        var handler = new MockHandler((_, _, body) =>
        {
            if (body!.Contains("shortStem"))
            {
                return JsonResponse("""
                    {"choices":[{"message":{"content":"{\"shortStem\":\"可爱女友居家日常\"}"}}]}
                    """);
            }
            return JsonResponse("""
                {"choices":[{"message":{"content":"{\"bestIndex\":1,\"confidence\":0.88,\"reason\":\"片名与时长匹配\"}"}}]}
                """);
        });

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        MetadataSearchResult[] cands = [
            new("MetaTube", "WRONG-01", "1", null, "Wrong Cut"),
            new("JavBus", "TARGET-01", "2", null, "Target Full"),
        ];

        // Disabled -> null with 0 calls
        Assert.Null(await service.TryPickBestCandidateIndexAsync("TARGET-01", "Target.mp4", 3600, cands));
        Assert.Equal(0, handler.CallCount);

        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-cache",
            Model: "grok-4"));

        AiCandidatePickResult? pick = await service.TryPickBestCandidateIndexAsync("TARGET-01", "Target.mp4", 3600, cands);
        Assert.NotNull(pick);
        Assert.Equal(1, pick!.Index);

        // Shorten stem first call hits HTTP, second hits AiResultCache
        AiShortenStemResult? s1 = await service.TryShortenStemAsync("[www.ad-site.net] 超长广告前缀 可爱女友居家日常完整未删减版", "", "可爱女友", 24);
        Assert.NotNull(s1);
        Assert.False(s1!.FromCache);
        Assert.Equal("可爱女友居家日常", s1.Stem);
        int countAfterFirst = handler.CallCount;

        AiShortenStemResult? s2 = await service.TryShortenStemAsync("[www.ad-site.net] 超长广告前缀 可爱女友居家日常完整未删减版", "", "可爱女友", 24);
        Assert.NotNull(s2);
        Assert.True(s2!.FromCache);
        Assert.Equal(countAfterFirst, handler.CallCount);
    }

    [Fact]
    public async Task WebEnrichAndActorProfile_UseAiFirstAndSkipRemainingTiersWhenSatisfied()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-tier0",
            Model: "grok-4",
            PreferForWebEnrich: true,
            PreferForActorProfile: true));

        long movieId = await SeedSampleMovieAsync(code: "FC2-PPV-7654321", title: "FC2-PPV-7654321", description: "", fileName: "FC2-PPV-7654321.mp4");

        // Enable only description health check so AI fills 100% of remainingRequired
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
            await MetadataHealthRules.WriteEnabledFieldsAsync(conn, tx, ["description"], CancellationToken.None);
            await tx.CommitAsync();
        }

        var aiHandler = new MockHandler((_, _, body) =>
        {
            if (body!.Contains("Actor name:"))
            {
                return JsonResponse("""
                    {"choices":[{"message":{"content":"{\"matchedName\":\"苍井空\",\"birthDate\":\"1983-11-11\",\"heightCm\":155,\"cup\":\"G\",\"description\":\"知名演员\",\"aliases\":[\"Sora Aoi\"],\"sourceUrl\":\"https://wiki.test/sora\",\"confidence\":0.92}"}}]}
                    """);
            }
            return JsonResponse("""
                {"choices":[{"message":{"content":"{\"code\":\"FC2-PPV-7654321\",\"title\":\"AI 补全标题\",\"description\":\"AI 联网补全的详细剧情简介\",\"studio\":\"卖家A\",\"actors\":[],\"genres\":[],\"confidence\":0.91,\"sourceUrl\":\"https://fc2.test/7654321\"}"}}]}
                """);
        });

        int crawlCalls = 0;
        int freeCalls = 0;
        var settingsService = new MetadataProviderSettingsService(Database);
        var aiService = new AiMetadataService(Database, settingsService,
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)), new AiResultCache(root));

        var crawlClient = new Crawl4AiClient(
            new Crawl4AiRateLimiter(2, 10),
            (_, _) => new HttpClient(new MockHandler((_, _, _) => { crawlCalls++; return new HttpResponseMessage(HttpStatusCode.InternalServerError); }), false),
            (_, _) => Task.CompletedTask);
        var freeClient = new FreeWebEnrichClient(
            (_, _) => new HttpClient(new MockHandler((_, _, _) => { freeCalls++; return new HttpResponseMessage(HttpStatusCode.NotFound); }), false),
            (_, _) => Task.CompletedTask);

        var enrich = new Crawl4AiWebEnrichService(
            Database,
            new MediaStoragePathResolver(Database, root),
            settingsService,
            crawlClient,
            new MetadataWriteService(Database),
            new ImageDownloadService(new StubHttpClientFactory(new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.NotFound)))),
            new TaskLogService(Database),
            freeClient: freeClient,
            aiService: aiService);

        WebEnrichLaunchResult launched = await enrich.EnqueueAsync([movieId], CancellationToken.None);
        Assert.Equal(1, launched.Count);
        await enrich.ProcessSingleTaskAsync(launched.TaskIds[0], CancellationToken.None);

        Assert.True(freeCalls > 0);
        Assert.Equal(0, crawlCalls);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT Description FROM Movies WHERE Id=$m";
            cmd.Parameters.AddWithValue("$m", movieId);
            Assert.Equal("AI 联网补全的详细剧情简介", Convert.ToString(await cmd.ExecuteScalarAsync()));
        }

        // B1 ActorProfileProviderService AI-first lookup
        long actorId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO Actors(Name, NormalizedName, CreatedAt, UpdatedAt) VALUES('苍井空', '苍井空', '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z'); SELECT last_insert_rowid();";
            actorId = Convert.ToInt64(await cmd.ExecuteScalarAsync());
        }

        var stubClientFactory = new StubHttpClientFactory(new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.NotFound)));
        var actorProviders = new ActorProfileProviderService(
            Database,
            settingsService,
            new MinnanoActorProfileProvider(stubClientFactory, settingsService),
            new WikipediaJpActorProfileProvider(stubClientFactory, settingsService),
            new ActorProfileService(Database),
            aiService: aiService);
        ActorProfilePreview actorPreview = await actorProviders.PreviewAsync(actorId, null, CancellationToken.None);
        ActorProfileCandidate aiActorCand = Assert.Single(actorPreview.Candidates, c => c.Source.StartsWith("AI (", StringComparison.Ordinal));
        Assert.Equal("1983-11-11", aiActorCand.Profile.BirthDate);
        Assert.Equal("G", aiActorCand.Profile.Cup);
    }

    [Fact]
    public async Task ParseNaturalSearch_ProducesValidSearchQueryParserTokens_AndCaches()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-search",
            Model: "grok-4"));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO TagCategories(Name, NormalizedName, SortOrder, CreatedAt, UpdatedAt)
                VALUES('服装', '服装', 1, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                INSERT OR IGNORE INTO Tags(CategoryId, Name, NormalizedName, Source, CreatedAt, UpdatedAt)
                VALUES((SELECT Id FROM TagCategories WHERE Name='服装' LIMIT 1), '泳衣', '泳衣', 'User', '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                """;
            await cmd.ExecuteNonQueryAsync();
        }

        var handler = new MockHandler((_, _, _) => JsonResponse("""
            {
              "choices": [{
                "message": {
                  "content": "{\"yearOp\":\">=\",\"year\":2023,\"ratingOp\":\">=\",\"rating\":4,\"tags\":[\"泳衣\"],\"keywords\":[\"4K\",\"中字\"],\"sort\":\"rating:desc\",\"explanation\":\"2023年及以后、评分4星以上、泳衣标签且包含4K与中字\"}"
                }
              }]
            }
            """));

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        AiNaturalSearchParseResultDto first = await service.ParseNaturalSearchAsync("2023 年后 4K 泳衣高分中字");
        Assert.True(first.UsedAi);
        Assert.False(first.FromCache);
        Assert.Equal("rating:desc", first.Sort);
        Assert.Contains("年份>=2023", first.StructuredQuery);
        Assert.Contains("评分>=4", first.StructuredQuery);
        Assert.Contains("标签:泳衣", first.StructuredQuery);

        SearchCriteria parsed = SearchQueryParser.Parse(first.StructuredQuery);
        Assert.NotNull(parsed.Year);
        Assert.Equal(SearchComparison.GreaterThanOrEqual, parsed.Year!.Comparison);
        Assert.Equal(2023, parsed.Year.Value);
        Assert.NotNull(parsed.Rating);
        Assert.Equal(SearchComparison.GreaterThanOrEqual, parsed.Rating!.Comparison);
        Assert.Equal(4, parsed.Rating.Value);
        Assert.Contains(parsed.Tags, t => t.Alternatives.Contains("泳衣"));
        Assert.Contains("4K", parsed.Keywords);

        AiNaturalSearchParseResultDto second = await service.ParseNaturalSearchAsync("2023 年后 4K 泳衣高分中字");
        Assert.True(second.FromCache);
        Assert.Equal(first.StructuredQuery, second.StructuredQuery);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ParseNaturalSearch_FallsBackGracefully_WhenDisabledOrFailed()
    {
        var handler = new MockHandler((_, _, _) => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("upstream error"),
        });

        var service = new AiMetadataService(Database, new MetadataProviderSettingsService(Database),
            new AiProviderClient((_, _) => new HttpClient(handler, false)), new AiResultCache(root));

        AiNaturalSearchParseResultDto disabledRes = await service.ParseNaturalSearchAsync("2023 年后 泳衣");
        Assert.False(disabledRes.UsedAi);
        Assert.Equal("2023 年后 泳衣", disabledRes.StructuredQuery);
        Assert.Equal(0, handler.CallCount);

        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-fail",
            Model: "grok-4"));

        AiNaturalSearchParseResultDto errorRes = await service.ParseNaturalSearchAsync("2023 年后 泳衣");
        Assert.False(errorRes.UsedAi);
        Assert.Equal("2023 年后 泳衣", errorRes.StructuredQuery);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task AiProviderClient_ChatUpgradesToResponsesWebSearchOn410_AndFallsBackToPlainChat()
    {
        var upgradeUrls = new List<string>();
        var upgradeHandler = new MockHandler((req, _, body) =>
        {
            upgradeUrls.Add(req.RequestUri!.AbsolutePath);
            if (req.RequestUri.AbsolutePath.EndsWith("/chat/completions", StringComparison.Ordinal))
            {
                Assert.Contains("search_parameters", body);
                return JsonResponse("{\"error\":{\"message\":\"Live search deprecated\"}}", HttpStatusCode.Gone);
            }
            Assert.Contains("web_search", body);
            return JsonResponse("""
                {
                  "output": [{
                    "content": [{
                      "type": "output_text",
                      "text": "{\"title\":\"升级成功\"}",
                      "annotations": [{
                        "type": "url_citation",
                        "url_citation": { "title": "Live Ref", "url": "https://ref.test/410" }
                      }]
                    }]
                  }]
                }
                """);
        });

        var upgradeClient = new AiProviderClient((_, _) => new HttpClient(upgradeHandler, disposeHandler: false));
        var cfg = new AiProviderSettingsDto(true, "https://relay.test/v1", "sk-upgrade", "grok-4.7", "chat_completions", EnableWebSearch: true);
        AiCallResult upRes = await upgradeClient.CompleteJsonAsync(cfg, null, "sys", "usr", allowWebSearch: true);
        Assert.True(upRes.Success);
        Assert.Contains("升级成功", upRes.JsonText);
        Assert.Equal(["/v1/chat/completions", "/v1/responses"], upgradeUrls);
        Assert.Single(upRes.Citations);

        var fallbackBodies = new List<string>();
        var fallbackHandler = new MockHandler((req, _, body) =>
        {
            fallbackBodies.Add($"{req.RequestUri!.AbsolutePath}:{body}");
            if (body!.Contains("search_parameters"))
                return JsonResponse("{\"error\":{\"message\":\"deprecated\"}}", HttpStatusCode.Gone);
            if (req.RequestUri.AbsolutePath.EndsWith("/responses", StringComparison.Ordinal))
                return JsonResponse("{\"error\":{\"message\":\"responses disabled\"}}", HttpStatusCode.NotFound);
            return JsonResponse("""
                {"choices":[{"message":{"content":"{\"title\":\"降级普通对话成功\"}"}}]}
                """);
        });

        var fallbackClient = new AiProviderClient((_, _) => new HttpClient(fallbackHandler, disposeHandler: false));
        var fallbackCfg = cfg with { Model = "grok-4.7-fallback" };
        AiCallResult fbRes = await fallbackClient.CompleteJsonAsync(fallbackCfg, null, "sys", "usr", allowWebSearch: true);
        Assert.True(fbRes.Success);
        Assert.Contains("降级普通对话成功", fbRes.JsonText);
        Assert.Equal(3, fallbackHandler.CallCount);
        Assert.DoesNotContain("search_parameters", fallbackBodies[2]);
    }

    [Fact]
    public async Task AiProviderClient_RejectsNonAsciiApiKey_WithChineseMessage()
    {
        var handler = new MockHandler((_, _, _) => JsonResponse("{}", HttpStatusCode.OK));
        var client = new AiProviderClient((_, _) => new HttpClient(handler, disposeHandler: false));
        var cfg = new AiProviderSettingsDto(true, "https://relay.test/v1", "sk-含中文密钥", "grok-4.7");

        ProviderConnectionResult testRes = await client.TestConnectionAsync(cfg, null);
        Assert.False(testRes.Success);
        Assert.Contains("含中文", testRes.Message);

        AiModelListResult listRes = await client.ListModelsAsync(cfg, null);
        Assert.False(listRes.Success);
        Assert.Contains("含中文", listRes.Message);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task PreviewAndApplyMovieEnrich_DiscoversImagesFromSourcePage_AndRespectsLockedImages()
    {
        await ConfigureAiSettingsAsync(new AiProviderSettingsDto(
            Enabled: true,
            BaseUrl: "https://api.x.ai/v1",
            ApiKey: "sk-img-test",
            Model: "grok-4.7"));

        using SKBitmap bmp = new(40, 40);
        using SKCanvas canvas = new(bmp);
        canvas.Clear(SKColors.DeepSkyBlue);
        using SKImage skImg = SKImage.FromBitmap(bmp);
        using SKData jpegData = skImg.Encode(SKEncodedImageFormat.Jpeg, 85);
        byte[] validJpeg = jpegData.ToArray();

        string lockedPosterPath = Path.Combine(root, "locked-poster.jpg");
        await File.WriteAllBytesAsync(lockedPosterPath, validJpeg);

        long movieId = await SeedSampleMovieAsync("SSIS-777", "SSIS-777", "", "", "SSIS-777.mp4");
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var imgCmd = conn.CreateCommand();
            imgCmd.CommandText = """
                INSERT INTO Images(MovieId, ImageType, FilePath, IsPrimary, Ownership, IsLocked, CreatedAt, UpdatedAt)
                VALUES($m, 'Poster', $p, 1, 'User', 1, '2026-12-08T00:00:00Z', '2026-12-08T00:00:00Z');
                """;
            imgCmd.Parameters.AddWithValue("$m", movieId);
            imgCmd.Parameters.AddWithValue("$p", lockedPosterPath);
            await imgCmd.ExecuteNonQueryAsync();
        }

        var aiHandler = new MockHandler((_, _, _) => JsonResponse("""
            {
              "choices": [{
                "message": {
                  "content": "{\"code\":\"SSIS-777\",\"title\":\"SSIS-777 测试标题\",\"confidence\":0.92,\"sources\":[{\"title\":\"Source\",\"url\":\"https://source.test/ssis-777\"}]}"
                }
              }]
            }
            """));

        string htmlPage = """
            <!doctype html><html><head>
            <title>SSIS-777 官方详情页</title>
            <meta property="og:image" content="https://cdn.test/poster.jpg" />
            </head><body>
            <h1>SSIS-777 官方详情页</h1>
            <p>这是用于验证从来源网页抓取封面和剧照缩略图并安全写入本地媒体目录的完整测试页面正文，内容长度充足以便通过静态页面解析校验。</p>
            <a class="sample-box" href="https://cdn.test/ssis-777/sample-01.jpg"><img src="https://cdn.test/ssis-777/sample-01.jpg" /></a>
            </body></html>
            """;

        var webHandler = new MockHandler((req, _, _) =>
        {
            string url = req.RequestUri!.AbsoluteUri;
            if (url == "https://source.test/ssis-777")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(htmlPage, System.Text.Encoding.UTF8, "text/html") };
            if (url is "https://cdn.test/poster.jpg" or "https://cdn.test/ssis-777/sample-01.jpg")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(validJpeg) { Headers = { ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg") } } };
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var settingsService = new MetadataProviderSettingsService(Database);
        var pathResolver = new MediaStoragePathResolver(Database, Path.Combine(root, "MediaStorage"));
        var freeWebClient = new FreeWebEnrichClient((_, _) => new HttpClient(webHandler, false), (_, _) => Task.CompletedTask);
        var imageDownload = new ImageDownloadService(new StubHttpClientFactory(webHandler));
        var previewStore = new CandidateCoverPreviewStore();

        var service = new AiMetadataService(
            Database,
            settingsService,
            new AiProviderClient((_, _) => new HttpClient(aiHandler, false)),
            new AiResultCache(root),
            metadataEditor: new MovieMetadataEditorService(Database, new NfoService(Database, pathResolver), new MovieNumberExtractor(Path.Combine(AppContext.BaseDirectory, "movie-number-rules.json"))),
            freeWebClient: freeWebClient,
            imageDownload: imageDownload,
            pathResolver: pathResolver,
            coverPreviews: previewStore);

        AiMovieEnrichPreviewDto preview = await service.PreviewMovieEnrichAsync(movieId);
        Assert.NotNull(preview.Images);
        AiImageCandidateDto posterCand = Assert.Single(preview.Images!, i => i.Type == "Poster");
        Assert.True(posterCand.IsLocked);
        Assert.False(posterCand.DefaultSelected);
        Assert.StartsWith("/api/videos/sync/candidate-cover/", posterCand.PreviewUrl);

        AiImageCandidateDto previewCand = Assert.Single(preview.Images!, i => i.Type == "Preview");
        Assert.False(previewCand.IsLocked);
        Assert.True(previewCand.DefaultSelected);

        // Even if client passes locked Poster + unlocked Preview, locked Poster must be ignored
        AiMovieEnrichApplyResultDto apply = await service.ApplyMovieEnrichAsync(
            movieId,
            new AiMovieEnrichApplyCommand(
                SelectedFields: [],
                Values: null,
                Actors: null,
                AddTagIds: null,
                DownloadImages:
                [
                    new AiImageApplyItem("Poster", posterCand.Url, posterCand.SourceUrl),
                    new AiImageApplyItem("Preview", previewCand.Url, previewCand.SourceUrl),
                ]));

        Assert.True(apply.Changed);
        Assert.Equal(1, apply.DownloadedImages);
        Assert.Equal(0, apply.FailedImages);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var checkLocked = conn.CreateCommand();
            checkLocked.CommandText = "SELECT FilePath FROM Images WHERE MovieId=$m AND ImageType='Poster'";
            checkLocked.Parameters.AddWithValue("$m", movieId);
            Assert.Equal(lockedPosterPath, Convert.ToString(await checkLocked.ExecuteScalarAsync()));

            await using var checkPreview = conn.CreateCommand();
            checkPreview.CommandText = "SELECT COUNT(*) FROM Images WHERE MovieId=$m AND ImageType='Preview' AND SourceProvider='AiWebEnrich'";
            checkPreview.Parameters.AddWithValue("$m", movieId);
            Assert.Equal(1L, Convert.ToInt64(await checkPreview.ExecuteScalarAsync()));
        }
    }
}

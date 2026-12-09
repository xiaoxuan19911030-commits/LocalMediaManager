using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Release352DeepSyncAndLimitTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-r352-deep-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string MediaStorageRoot => Path.Combine(root, "MediaStorage");

    public Release352DeepSyncAndLimitTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MediaStorageRoot);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private sealed class RecordingHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public ConcurrentQueue<string> RequestedPaths { get; } = new();

        public HttpClient CreateClient(string name) => new(new Handler(this, responder), disposeHandler: true);

        private sealed class Handler(RecordingHttpClientFactory owner, Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                owner.RequestedPaths.Enqueue(request.RequestUri?.AbsoluteUri ?? string.Empty);
                return Task.FromResult(responder(request));
            }
        }
    }

    private static byte[] CreatePng(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private MetadataSyncExecutor CreateExecutor(RecordingHttpClientFactory httpFactory)
    {
        var settings = new MetadataProviderSettingsService(Database);
        var metaTube = new MetaTubeProvider(httpFactory);
        var javBus = new JavBusProvider(httpFactory);
        var amane = new AmaneProvider(httpFactory);
        var extractor = new MovieNumberExtractor(FindMovieNumberRules());
        var composite = new CompositeMetadataProvider(amane, metaTube, javBus, extractor);
        var diagnostics = new ProviderDiagnosticsService(settings, metaTube, javBus, enableNetworkFiltering: false);
        var resolver = new MediaStoragePathResolver(Database, root, MediaStorageRoot);
        return new MetadataSyncExecutor(
            Database,
            resolver,
            settings,
            diagnostics,
            composite,
            new MetadataWriteService(Database),
            new ImageDownloadService(httpFactory),
            new NfoService(Database, resolver),
            new TaskLogService(Database),
            movieNumberExtractor: extractor,
            autoSyncFailures: new MetadataAutoSyncFailureService(Database));
    }

    private async Task ConfigureMetaTubeOnlyAsync()
    {
        var settings = new MetadataProviderSettingsService(Database);
        await settings.SaveMetaTubeAsync(new(true, "http://127.0.0.1:8080/", 15, true, false, false, false));
        await settings.SaveJavBusAsync(new(false, 3, "https://www.javbus.com/", 15, 0, "", true, true, []));
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await MetadataProviderSettingsService.StoreAmaneAsync(conn, tx, SettingsDefaults.Amane with { Enabled = false });
        await MetadataProviderSettingsService.StoreNetworkAsync(conn, tx, ProviderNetworkSettingsDto.Default);
        await tx.CommitAsync();
        settings.InvalidateCache();
    }

    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            string file = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("movie-number-rules.json");
    }

    private async Task<string?> WaitTaskSummaryAsync(MetadataSyncExecutor executor, long taskId)
    {
        await executor.StartAsync(CancellationToken.None);
        try
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await using var conn = new SqliteConnection($"Data Source={Database}");
                await conn.OpenAsync();
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "SELECT Status, ResultSummary FROM Tasks WHERE Id=$id";
                cmd.Parameters.AddWithValue("$id", taskId);
                await using var r = await cmd.ExecuteReaderAsync();
                if (await r.ReadAsync())
                {
                    string status = r.IsDBNull(0) ? "" : r.GetString(0);
                    string? summary = r.IsDBNull(1) ? null : r.GetString(1);
                    if (status is "Completed" or "CompletedWithErrors" or "CompletedWithWarnings" or "Failed" or "NoResult" or "Blocked" or "Cancelled")
                        return summary;
                }
                await Task.Delay(40);
            }
            throw new TimeoutException($"Task {taskId} did not finish in time.");
        }
        finally
        {
            await executor.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task DeepSyncSkipsAlreadyPopulatedFieldsAndImagesAndReportsExactAdditions()
    {
        await ConfigureMetaTubeOnlyAsync();
        byte[] existingPosterBytes = CreatePng(64, 96, SKColors.Navy);
        byte[] remotePosterBytes = CreatePng(64, 96, SKColors.Red);
        byte[] remoteFanartBytes = CreatePng(128, 72, SKColors.DarkGreen);

        string movieDir = Path.Combine(MediaStorageRoot, "DEEP-001");
        Directory.CreateDirectory(movieDir);
        string posterPath = Path.Combine(movieDir, "DEEP-001-poster.jpg");
        await File.WriteAllBytesAsync(posterPath, existingPosterBytes);

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using (var libCmd = conn.CreateCommand())
            {
                libCmd.CommandText = "INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('Main','Standard',1,0,$at,$at);";
                libCmd.Parameters.AddWithValue("$at", now);
                await libCmd.ExecuteNonQueryAsync();
            }
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = """
                    INSERT INTO Movies(Code,Title,Description,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                    VALUES('DEEP-001','Original Kept Title','',NULL,5400,1,'done',$at,$at,$at);
                    SELECT last_insert_rowid();
                    """;
                mCmd.Parameters.AddWithValue("$at", now);
                movieId = Convert.ToInt64(await mCmd.ExecuteScalarAsync());
            }
            string videoPath = Path.Combine(root, "DEEP-001.mp4");
            await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4]);
            await using (var relCmd = conn.CreateCommand())
            {
                relCmd.CommandText = """
                    INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                    VALUES($m,1,$vpath,lower($vpath),'DEEP-001.mp4','.mp4',4,'Video','Standard',1,'Present',5400,$at,$at);

                    INSERT INTO Actors(Name,NormalizedName,CreatedAt,UpdatedAt) VALUES('Existing Actor','EXISTING ACTOR',$at,$at);
                    INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES($m,last_insert_rowid(),1);

                    INSERT INTO Genres(Name,NormalizedName) VALUES('Existing Genre','EXISTING GENRE');
                    INSERT INTO MovieGenres(MovieId,GenreId) VALUES($m,last_insert_rowid());

                    INSERT INTO Directors(Name,NormalizedName) VALUES('Existing Director','EXISTING DIRECTOR');
                    INSERT INTO MovieDirectors(MovieId,DirectorId) VALUES($m,last_insert_rowid());

                    INSERT INTO Studios(Name,NormalizedName) VALUES('Existing Studio','EXISTING STUDIO');
                    INSERT INTO MovieStudios(MovieId,StudioId) VALUES($m,last_insert_rowid());

                    INSERT INTO Series(Name,NormalizedName) VALUES('Existing Series','EXISTING SERIES');
                    INSERT INTO MovieSeries(MovieId,SeriesId) VALUES($m,last_insert_rowid());

                    INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt)
                    VALUES($m,'Poster',$poster,1,0,'Provider',$at,$at);
                    """;
                relCmd.Parameters.AddWithValue("$m", movieId);
                relCmd.Parameters.AddWithValue("$vpath", videoPath);
                relCmd.Parameters.AddWithValue("$poster", posterPath);
                relCmd.Parameters.AddWithValue("$at", now);
                await relCmd.ExecuteNonQueryAsync();
            }
        }

        var httpFactory = new RecordingHttpClientFactory(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("/v1/movies/search", StringComparison.OrdinalIgnoreCase))
            {
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"data":[{"provider":"FANZA","id":"d1","number":"DEEP-001","title":"Remote New Title"}]}""", Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("/v1/movies/FANZA/d1", StringComparison.OrdinalIgnoreCase))
            {
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {"data":{"provider":"FANZA","id":"d1","number":"DEEP-001","title":"Remote New Title","summary":"New Description Plot","runtime":90,"release_date":"2025-11-12","director":"Remote Director","maker":"Remote Studio","series":"Remote Series","backdrop_url":"https://img.example/backdrop.png","actors":["Remote Actor"],"genres":["Remote Genre"]}}
                        """, Encoding.UTF8, "application/json")
                };
            }
            if (url.Contains("/v1/images/primary/", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(remotePosterBytes) { Headers = { ContentType = new("image/png") } } };
            if (url.Contains("backdrop.png", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(remoteFanartBytes) { Headers = { ContentType = new("image/png") } } };
            return new(HttpStatusCode.NotFound);
        });

        using MetadataSyncExecutor executor = CreateExecutor(httpFactory);
        MetadataSyncLaunchResult launch = await executor.EnqueueAsync(movieId, "manual", overwrite: false, deepRetry: true);
        string? summary = await WaitTaskSummaryAsync(executor, launch.TaskId);

        Assert.NotNull(summary);
        Assert.Contains("已补充：", summary);
        Assert.Contains("简介", summary);
        Assert.Contains("发行日期", summary);
        Assert.Contains("背景图", summary);
        Assert.DoesNotContain("演员", summary);
        Assert.DoesNotContain("封面图", summary);
        Assert.DoesNotContain(httpFactory.RequestedPaths, p => p.Contains("/v1/images/primary/", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(existingPosterBytes, await File.ReadAllBytesAsync(posterPath));

        await using (var verify = new SqliteConnection($"Data Source={Database}"))
        {
            await verify.OpenAsync();
            await using var cmd = verify.CreateCommand();
            cmd.CommandText = """
                SELECT Title, Description, ReleaseDate,
                       (SELECT COUNT(*) FROM MovieActors WHERE MovieId=$m),
                       (SELECT COUNT(*) FROM MovieGenres WHERE MovieId=$m),
                       (SELECT COUNT(*) FROM MovieDirectors WHERE MovieId=$m),
                       (SELECT COUNT(*) FROM MovieStudios WHERE MovieId=$m),
                       (SELECT COUNT(*) FROM MovieSeries WHERE MovieId=$m),
                       (SELECT COUNT(*) FROM Images WHERE MovieId=$m AND ImageType='Fanart')
                  FROM Movies WHERE Id=$m
                """;
            cmd.Parameters.AddWithValue("$m", movieId);
            await using var r = await cmd.ExecuteReaderAsync();
            Assert.True(await r.ReadAsync());
            Assert.Equal("Original Kept Title", r.GetString(0));
            Assert.Equal("New Description Plot", r.GetString(1));
            Assert.Equal("2025-11-12", r.GetString(2));
            Assert.Equal(1, r.GetInt64(3));
            Assert.Equal(1, r.GetInt64(4));
            Assert.Equal(1, r.GetInt64(5));
            Assert.Equal(1, r.GetInt64(6));
            Assert.Equal(1, r.GetInt64(7));
            Assert.Equal(1, r.GetInt64(8));
        }
    }

    [Fact]
    public async Task DeepSyncReportsNoNewContentWhenMetadataAndImagesAlreadyComplete()
    {
        await ConfigureMetaTubeOnlyAsync();
        byte[] imgBytes = CreatePng(64, 96, SKColors.Teal);
        string movieDir = Path.Combine(MediaStorageRoot, "DEEP-002");
        Directory.CreateDirectory(movieDir);
        string posterPath = Path.Combine(movieDir, "DEEP-002-poster.jpg");
        string fanartPath = Path.Combine(movieDir, "DEEP-002-fanart.jpg");
        string nfoPath = Path.Combine(movieDir, "DEEP-002.nfo");
        await File.WriteAllBytesAsync(posterPath, imgBytes);
        await File.WriteAllBytesAsync(fanartPath, imgBytes);
        await File.WriteAllTextAsync(nfoPath, "<movie><title>Already Complete</title></movie>");

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using (var libCmd = conn.CreateCommand())
            {
                libCmd.CommandText = "INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('Main','Standard',1,0,$at,$at);";
                libCmd.Parameters.AddWithValue("$at", now);
                await libCmd.ExecuteNonQueryAsync();
            }
            await using (var mCmd = conn.CreateCommand())
            {
                mCmd.CommandText = """
                    INSERT INTO Movies(Code,Title,Description,ReleaseDate,DurationSeconds,NfoPath,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                    VALUES('DEEP-002','Already Complete','Existing Plot','2024-05-01',6000,$nfo,1,'done',$at,$at,$at);
                    SELECT last_insert_rowid();
                    """;
                mCmd.Parameters.AddWithValue("$nfo", nfoPath);
                mCmd.Parameters.AddWithValue("$at", now);
                movieId = Convert.ToInt64(await mCmd.ExecuteScalarAsync());
            }
            string videoPath = Path.Combine(root, "DEEP-002.mp4");
            await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4]);
            await using var relCmd = conn.CreateCommand();
            relCmd.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
                VALUES($m,1,$vpath,lower($vpath),'DEEP-002.mp4','.mp4',4,'Video','Standard',1,'Present',6000,$at,$at);
                INSERT INTO Actors(Name,NormalizedName,CreatedAt,UpdatedAt) VALUES('Actor One','ACTOR ONE',$at,$at);
                INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES($m,last_insert_rowid(),1);
                INSERT INTO Genres(Name,NormalizedName) VALUES('Genre One','GENRE ONE');
                INSERT INTO MovieGenres(MovieId,GenreId) VALUES($m,last_insert_rowid());
                INSERT INTO Directors(Name,NormalizedName) VALUES('Director One','DIRECTOR ONE');
                INSERT INTO MovieDirectors(MovieId,DirectorId) VALUES($m,last_insert_rowid());
                INSERT INTO Studios(Name,NormalizedName) VALUES('Studio One','STUDIO ONE');
                INSERT INTO MovieStudios(MovieId,StudioId) VALUES($m,last_insert_rowid());
                INSERT INTO Series(Name,NormalizedName) VALUES('Series One','SERIES ONE');
                INSERT INTO MovieSeries(MovieId,SeriesId) VALUES($m,last_insert_rowid());
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m,'Poster',$poster,1,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m,'Fanart',$fanart,1,0,'Provider',$at,$at);
                INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,CreatedAt,UpdatedAt) VALUES($m,$nfo,'User',1,$at,$at);
                """;
            relCmd.Parameters.AddWithValue("$m", movieId);
            relCmd.Parameters.AddWithValue("$vpath", videoPath);
            relCmd.Parameters.AddWithValue("$poster", posterPath);
            relCmd.Parameters.AddWithValue("$fanart", fanartPath);
            relCmd.Parameters.AddWithValue("$nfo", nfoPath);
            relCmd.Parameters.AddWithValue("$at", now);
            await relCmd.ExecuteNonQueryAsync();
        }

        var httpFactory = new RecordingHttpClientFactory(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("/v1/movies/search", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"provider":"FANZA","id":"d2","number":"DEEP-002","title":"Remote Title"}]}""", Encoding.UTF8, "application/json") };
            if (url.Contains("/v1/movies/FANZA/d2", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"provider":"FANZA","id":"d2","number":"DEEP-002","title":"Remote Title","summary":"Remote Plot","runtime":100,"release_date":"2024-05-01","actors":["Other Actor"],"genres":["Other Genre"]}}""", Encoding.UTF8, "application/json") };
            return new(HttpStatusCode.NotFound);
        });

        using MetadataSyncExecutor executor = CreateExecutor(httpFactory);
        MetadataSyncLaunchResult launch = await executor.EnqueueAsync(movieId, "manual", overwrite: false, deepRetry: true);
        string? summary = await WaitTaskSummaryAsync(executor, launch.TaskId);

        Assert.NotNull(summary);
        Assert.Contains("未补充新内容", summary);
    }

    [Fact]
    public async Task SmartOrganizationReaderReturnsOver500IssuesWhenUnlimitedRequested()
    {
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using (var libCmd = conn.CreateCommand())
            {
                libCmd.Transaction = tx;
                libCmd.CommandText = "INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('Main','Standard',1,0,$at,$at);";
                libCmd.Parameters.AddWithValue("$at", now);
                await libCmd.ExecuteNonQueryAsync();
            }

            await using var movCmd = conn.CreateCommand();
            movCmd.Transaction = tx;
            movCmd.CommandText = "INSERT INTO Movies(Code,Title,Description,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES($code,$title,'',0,'pending',$at,$at,$at); SELECT last_insert_rowid();";
            var codeParam = movCmd.Parameters.Add("$code", SqliteType.Text);
            var titleParam = movCmd.Parameters.Add("$title", SqliteType.Text);
            movCmd.Parameters.AddWithValue("$at", now);

            await using var mfCmd = conn.CreateCommand();
            mfCmd.Transaction = tx;
            mfCmd.CommandText = "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES($m,1,$p,lower($p),$n,'.mp4',100,'Video','Standard',1,'Present',$at,$at);";
            var mfMovie = mfCmd.Parameters.Add("$m", SqliteType.Integer);
            var mfPath = mfCmd.Parameters.Add("$p", SqliteType.Text);
            var mfName = mfCmd.Parameters.Add("$n", SqliteType.Text);
            mfCmd.Parameters.AddWithValue("$at", now);

            for (int i = 1; i <= 520; i++)
            {
                string code = $"CAP-{i:0000}";
                codeParam.Value = code;
                titleParam.Value = code;
                long movieId = Convert.ToInt64(await movCmd.ExecuteScalarAsync());
                mfMovie.Value = movieId;
                mfPath.Value = Path.Combine(root, $"{code}.mp4");
                mfName.Value = $"{code}.mp4";
                await mfCmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        SmartOrganizationReportDto report = await SmartOrganizationReader.ReadAsync(Database, "all", limit: 0, forceRefresh: true);
        Assert.True(report.Issues.Count >= 520, $"Expected >=520 issues without 500 cap, got {report.Issues.Count}");
    }
}

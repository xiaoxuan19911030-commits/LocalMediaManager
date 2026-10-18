using System.Net;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed partial class MetadataSyncWorkflowTests
{
    private async Task<string> SeedRepairMovie(long id = 1, string code = "TEST-001")
    {
        await using var db = await Open();
        await InsertMovie(db, id, code);
        var directory = Path.Combine(root, "media", id.ToString()); Directory.CreateDirectory(directory);
        string video = Path.Combine(directory, code + ".mp4"); await File.WriteAllTextAsync(video, "test video");
        await Execute(db, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES($id,$path,$path,$name,'Video','Test',1,'Present','at','at')", ("$id", id), ("$path", video), ("$name", Path.GetFileName(video)));
        return directory;
    }

    private async Task<string> RepairPicture(string directory, string name)
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, name); await File.WriteAllBytesAsync(path, CreatePng(100, 120, SKColors.Blue)); return path;
    }

    private async Task RegisterRepairPicture(long id, string type, string path, bool locked = false)
    {
        await using var db = await Open();
        await Execute(db, "INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($id,$type,$path,1,$locked,$owner,'at','at')", ("$id", id), ("$type", type), ("$path", path), ("$locked", locked ? 1 : 0), ("$owner", locked ? "User" : "Provider"));
    }

    private async Task<string> AwaitRepair(long taskId)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (true) {
            await Task.Delay(30, timeout.Token);
            await using var db = await Open();
            var state = await Text(db, $"SELECT Status FROM Tasks WHERE Id={taskId}");
            if (state is "Completed" or "CompletedWithErrors" or "Failed" or "Cancelled") return state;
        }
    }

    [Theory]
    [InlineData("Poster")]
    [InlineData("Fanart")]
    [InlineData("Both")]
    public async Task ImageRepairRestoresExistingWithoutAnyProviderRequest(string missing)
    {
        string directory = await SeedRepairMovie();
        foreach (string type in new[] { "Poster", "Fanart" }) {
            string path = await RepairPicture(directory, type.ToLowerInvariant() + ".png");
            if (missing != "Both" && type != missing) await RegisterRepairPicture(1, type, path, true);
        }
        int requests = 0;
        var factory = new FakeHttpClientFactory(_ => { requests++; return new(HttpStatusCode.ServiceUnavailable); });
        var executor = RepairExecutor(factory);
        var tasks = await executor.EnqueueImageRepairAsync(new([1]));
        await executor.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitRepair(tasks[0].TaskId)); Assert.Equal(0, requests);
            await using var db = await Open();
            Assert.Equal(2, await Scalar(db, "SELECT COUNT(*) FROM Images WHERE MovieId=1"));
            Assert.Equal(0, await Scalar(db, "SELECT IsScraped FROM Movies WHERE Id=1"));
            Assert.Equal("TEST-001", await Text(db, "SELECT Title FROM Movies WHERE Id=1"));
            Assert.Empty(await SmartOrganizationReader.ReadImageIssueIdsAsync(Database));
            Assert.True(File.Exists(Path.Combine(directory, "TEST-001.mp4")));
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    [Fact]
    public async Task ImageRepairRestoresWrongAssociationAndInvalidatesCache()
    {
        string directory = await SeedRepairMovie();
        await RepairPicture(directory, "poster.png"); await RepairPicture(directory, "fanart.png");
        await RegisterRepairPicture(1, "Poster", Path.Combine(directory, "wrong", "poster.png"));
        await using (var db = await Open())
            await Execute(db, "INSERT INTO ImageCacheEntries(MovieId,SourceImagePath,CachePath,CacheKind,CreatedAt,LastAccessedAt) VALUES(1,'missing-source','missing-cache','Test','at','at')");
        var executor = CreateExecutor(); var tasks = await executor.EnqueueImageRepairAsync(new([1]));
        await executor.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitRepair(tasks[0].TaskId));
            await using var db = await Open(); Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM ImageCacheEntries"));
            var report = await SmartOrganizationReader.ReadAsync(Database, "images", 500);
            Assert.Empty(report.Issues); Assert.Equal(0, report.Categories.Single(item => item.Key == "images").Count);
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    [Fact]
    public async Task ImageRepairHealthyImagesAreNotDownloadedOrChanged()
    {
        string directory = await SeedRepairMovie();
        foreach (string type in new[] { "Poster", "Fanart" }) await RegisterRepairPicture(1, type, await RepairPicture(directory, type + ".png"), true);
        await using (var db = await Open())
            await Execute(db, "INSERT INTO ImageCacheEntries(MovieId,SourceImagePath,CachePath,CacheKind,CreatedAt,LastAccessedAt) VALUES(1,'existing-original','expired-cache','Test','at','at')");
        var executor = CreateExecutor(); var tasks = await executor.EnqueueImageRepairAsync(new([1]));
        await executor.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitRepair(tasks[0].TaskId));
            await using var db = await Open(); Assert.Equal(2, await Scalar(db, "SELECT COUNT(*) FROM Images WHERE IsLocked=1 AND Ownership='User'"));
            Assert.Equal(0, await Scalar(db, "SELECT COUNT(*) FROM ImageCacheEntries"));
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    [Fact]
    public async Task ImageRepairMissingLockedImageAndNoProviderResultAreExplicit()
    {
        string directory = await SeedRepairMovie();
        await RegisterRepairPicture(1, "Poster", Path.Combine(directory, "manual.png"), true);
        await RepairPicture(directory, "poster.png");
        var factory = new FakeHttpClientFactory(_ => new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":[]}") });
        var executor = RepairExecutor(factory); var tasks = await executor.EnqueueImageRepairAsync(new([1]));
        await executor.StartAsync(default);
        try {
            Assert.Equal("Failed", await AwaitRepair(tasks[0].TaskId));
            var state = Assert.Single(await executor.ReadImageRepairStatesAsync([tasks[0].TaskId]));
            Assert.Contains("锁定", state.Message); Assert.Contains("没有返回匹配结果", state.Message);
            await using var db = await Open(); Assert.Equal(1, await Scalar(db, "SELECT COUNT(*) FROM Images"));
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    [Theory]
    [InlineData("Poster")]
    [InlineData("Fanart")]
    [InlineData("Both")]
    public async Task ImageRepairDownloadsOnlyMissingTypesWithoutMetadataOrNfoWrites(string missing)
    {
        string directory = await SeedRepairMovie();
        string nfo = Path.Combine(directory, "movie.nfo"); await File.WriteAllTextAsync(nfo, "keep nfo");
        var resolver = new MediaStoragePathResolver(Database, root);
        var oldPoster = await resolver.ResolveForMovieAsync(1, "Poster", ".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(oldPoster.FullPath)!);
        await File.WriteAllTextAsync(oldPoster.FullPath, "preserve invalid old image");
        foreach (string type in new[] { "Poster", "Fanart" })
            if (missing != "Both" && type != missing) await RegisterRepairPicture(1, type, await RepairPicture(directory, type + ".png"), true);
        int downloads = 0;
        var png = CreatePng(120, 160, SKColors.Green);
        var factory = new FakeHttpClientFactory(request => {
            if (request.RequestUri!.AbsolutePath.Contains("search")) return new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":[{\"provider\":\"FANZA\",\"id\":\"1\",\"number\":\"TEST-001\"}]}") };
            if (request.RequestUri.AbsolutePath.Contains("images") || request.RequestUri.Host == "img.example") {
                downloads++; var content = new ByteArrayContent(png); content.Headers.ContentType = new("image/png"); return new(HttpStatusCode.OK) { Content = content };
            }
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":{\"provider\":\"FANZA\",\"id\":\"1\",\"number\":\"TEST-001\",\"title\":\"do not write\",\"summary\":\"do not write\",\"backdrop_url\":\"https://img.example/fanart.png\"}}") };
        });
        var settings = new MetadataProviderSettingsService(Database);
        await settings.SaveMetaTubeAsync(new(true, "http://localhost:8080/", 10, true, false, false, true));
        var executor = RepairExecutor(factory); var tasks = await executor.EnqueueImageRepairAsync(new([1]));
        await executor.StartAsync(default);
        try {
            Assert.Equal("Completed", await AwaitRepair(tasks[0].TaskId));
            Assert.Equal(missing == "Both" ? 2 : 1, downloads);
            await using var db = await Open(); Assert.Equal("TEST-001", await Text(db, "SELECT Title FROM Movies WHERE Id=1"));
            Assert.Equal(0, await Scalar(db, "SELECT IsScraped FROM Movies WHERE Id=1"));
            Assert.Equal("keep nfo", await File.ReadAllTextAsync(nfo));
            Assert.Equal("preserve invalid old image", await File.ReadAllTextAsync(oldPoster.FullPath));
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    [Fact]
    public async Task ImageRepairBatchPausesCancelsAndContinuesPastFailure()
    {
        for (int id = 1; id <= 3; id++) {
            string directory = await SeedRepairMovie(id, $"TEST-{id:000}");
            await RepairPicture(directory, "poster.png"); await RepairPicture(directory, "fanart.png");
        }
        await RegisterRepairPicture(1, "Poster", Path.Combine(root, "missing-manual.png"), true);
        var executor = CreateExecutor(); var tasks = await executor.EnqueueImageRepairAsync(new(All: true));
        Assert.Equal(3, tasks.Count);
        Assert.Equal(1, (await executor.ControlQueuedImageRepairsAsync(new([tasks[1].TaskId], "pause"))).Count);
        Assert.Equal(1, (await executor.ControlQueuedImageRepairsAsync(new([tasks[2].TaskId], "cancel"))).Count);
        await executor.StartAsync(default);
        try {
            Assert.Equal("CompletedWithErrors", await AwaitRepair(tasks[0].TaskId));
            Assert.Contains((await executor.ReadImageRepairStatesAsync(tasks.Select(task => task.TaskId).ToArray())), task => task.Status == "Paused");
            await executor.ControlQueuedImageRepairsAsync(new([tasks[1].TaskId], "resume"));
            Assert.Equal("Completed", await AwaitRepair(tasks[1].TaskId));
            Assert.Contains((await executor.ReadImageRepairStatesAsync(tasks.Select(task => task.TaskId).ToArray())), task => task.Status == "Cancelled");
        } finally { await executor.StopAsync(default); executor.Dispose(); }
    }

    private MetadataSyncExecutor RepairExecutor(IHttpClientFactory factory)
    {
        var settings = new MetadataProviderSettingsService(Database); var resolver = new MediaStoragePathResolver(Database, root);
        return new(Database, resolver, settings, CreateDiagnostics(settings, factory), new MetaTubeProvider(factory), new MetadataWriteService(Database), new ImageDownloadService(factory), new NfoService(Database, resolver), new TaskLogService(Database));
    }

    [Fact]
    public async Task ImageRepairAllQueuesBeyondVisibleFiveHundredWithoutExecuting()
    {
        await using (var db = await Open()) {
            await Execute(db, """
                WITH RECURSIVE n(x) AS (SELECT 1 UNION ALL SELECT x+1 FROM n WHERE x<501)
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                SELECT x,'TEST-'||x,'Movie',0,0,'pending','Test','at','at' FROM n;
                INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                SELECT Id,'/test/'||Id||'.mp4','/test/'||Id||'.mp4',Id||'.mp4','Video','Test',1,'Present','at','at' FROM Movies;
                """);
        }
        using var executor = CreateExecutor();
        var tasks = await executor.EnqueueImageRepairAsync(new(All: true));
        Assert.Equal(501, tasks.Count); Assert.All(tasks, task => Assert.True(task.TaskId > 0));
        Assert.Equal(501, (await executor.EnqueueImageRepairAsync(new(All: true))).Count);
        await using var verify = await Open(); Assert.Equal(501, await Scalar(verify, "SELECT COUNT(*) FROM Tasks"));
    }

    [Fact]
    public async Task ImageRepairSkipsMoviesWithoutNumber()
    {
        string directory = await SeedRepairMovie(1, "");
        await RepairPicture(directory, "poster.png");

        var executor = CreateExecutor();
        var result = Assert.Single(await executor.EnqueueImageRepairAsync(new([1])));

        Assert.Equal(0, result.TaskId);
        Assert.Equal("Skipped", result.Status);
        Assert.Contains("没有番号", result.Message);
        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Sync' AND CurrentMovieId=1"));
    }

    [Fact]
    public async Task ImageRepairRejectsSharedCandidateAndAmbiguousGenericDirectory()
    {
        string directory = await SeedRepairMovie();
        string poster = await RepairPicture(directory, "poster.png");
        await File.WriteAllTextAsync(Path.Combine(directory, "other-movie.mkv"), "unregistered other movie");
        await using (var db = await Open()) await InsertMovie(db, 2, "OTHER-001");
        await RegisterRepairPicture(2, "Poster", poster);
        var resolver = new MediaStoragePathResolver(Database, root);
        var service = new ImageWorkflowService(Database, root, resolver);
        await service.RecoverRepairImagesAsync(new(1, "TEST-001", null, null, null, 0, Path.Combine(directory, "TEST-001.mp4"), null), default);
        await Assert.ThrowsAsync<IOException>(() => service.AttachRepairImageAsync(1, "Poster", poster, "LocalRecovery", default));
        await using var check = await Open(); Assert.Equal(0, await Scalar(check, "SELECT COUNT(*) FROM Images WHERE MovieId=1"));
        Assert.True(File.Exists(poster));
    }

    [Fact]
    public async Task ImageRepairNetworkWaitDoesNotHoldWriterOrBlockMovieWall()
    {
        await SeedRepairMovie(); await SeedRepairMovie(2, "OTHER-002");
        await using (var db = await Open()) await Execute(db, "PRAGMA journal_mode=WAL");
        var gateProvider = new WaitingRepairProvider();
        var settings = new MetadataProviderSettingsService(Database); var resolver = new MediaStoragePathResolver(Database, root);
        var factory = new FakeHttpClientFactory(_ => new(HttpStatusCode.ServiceUnavailable));
        using var executor = new MetadataSyncExecutor(Database, resolver, settings, CreateDiagnostics(settings, factory), gateProvider,
            new MetadataWriteService(Database), new ImageDownloadService(factory), new NfoService(Database, resolver), new TaskLogService(Database));
        var task = Assert.Single(await executor.EnqueueImageRepairAsync(new([1])));
        await executor.StartAsync(default);
        try {
            await gateProvider.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await using var db = await Open();
            await using var write = db.CreateCommand(); write.CommandTimeout = 1;
            write.CommandText = "UPDATE Movies SET Title='foreground update' WHERE Id=2";
            await write.ExecuteNonQueryAsync();
            var page = await ProductReader.ReadVideosPageAsync(Database, "http://localhost", "", "newest", 20, 0).WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(2, page.Items.Count);
            gateProvider.Release.TrySetResult();
            Assert.Equal("Failed", await AwaitRepair(task.TaskId));
        } finally { gateProvider.Release.TrySetResult(); await executor.StopAsync(default); }
    }

    private sealed class WaitingRepairProvider : IMetadataProvider
    {
        public string Name => "MetaTube";
        public TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<IReadOnlyList<MetadataSearchResult>> SearchAsync(string code, MetadataProviderContext settings, CancellationToken token) {
            Entered.TrySetResult(); await Release.Task.WaitAsync(token); return [];
        }
        public Task<ProviderMetadata?> GetMetadataAsync(MetadataSearchResult result, MetadataProviderContext settings, CancellationToken token) => throw new NotSupportedException();
        public Task<IReadOnlyList<MetadataImage>> GetImagesAsync(ProviderMetadata metadata, CancellationToken token) => throw new NotSupportedException();
        public Task<ProviderConnectionResult> TestConnectionAsync(MetadataProviderContext settings, CancellationToken token) => throw new NotSupportedException();
    }
}

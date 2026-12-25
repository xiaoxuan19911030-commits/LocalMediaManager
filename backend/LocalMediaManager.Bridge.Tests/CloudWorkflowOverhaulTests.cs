using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CloudWorkflowOverhaulTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-cloud-overhaul-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public CloudWorkflowOverhaulTests()
    {
        Directory.CreateDirectory(root);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    [Fact]
    public void WebDavParsePropfind_StripsBaseUriPathPrefix_AndPreventsDoubleDav()
    {
        var context = new RemoteStorageContext(1, RemoteConnectionProtocol.WebDav, "http://nas:5244/dav",
            "", new RemoteConnectionSecret(), "/", RemoteNetworkPolicy.Direct, RiskControlEnabled: true);
        const string xml = """
            <?xml version="1.0"?>
            <d:multistatus xmlns:d="DAV:">
              <d:response>
                <d:href>/dav/115/movie.mp4</d:href>
                <d:propstat>
                  <d:prop><d:resourcetype/><d:getcontentlength>123</d:getcontentlength></d:prop>
                  <d:status>HTTP/1.1 200 OK</d:status>
                </d:propstat>
              </d:response>
            </d:multistatus>
            """;

        IReadOnlyList<RemoteDirectoryEntry> entries = WebDavStorageProvider.ParsePropfind(xml, context, "/115");
        RemoteDirectoryEntry entry = Assert.Single(entries);
        Assert.Equal("/115/movie.mp4", entry.Path);

        string url = WebDavStorageProvider.BuildWebDavUrl(context.BaseUrl, entry.Path);
        Assert.Single(Regex.Matches(url, "/dav/", RegexOptions.IgnoreCase));
    }

    [Fact]
    public void CloudScan_ShouldReadNextPage_StopsOnFullSinglePage()
    {
        Assert.False(CloudLibraryScanService.ShouldReadNextPage(1, 250, 250, 250, 0));
        Assert.False(CloudLibraryScanService.ShouldReadNextPage(1, 200, 250, 250, 0));
    }

    [Fact]
    public void ValidateCleanup_AllowsCleanEmptyDirectoryWhileBlockingUnreachableRoot()
    {
        Assert.True(CloudLibraryPolicy.ValidateCleanup(true, true, 5, 5, allowEmptySmallLibrary: false).Allowed);
        Assert.True(CloudLibraryPolicy.ValidateCleanup(true, true, 12, 12, allowEmptySmallLibrary: true).Allowed);
        Assert.False(CloudLibraryPolicy.ValidateCleanup(false, true, 5, 5, allowEmptySmallLibrary: true).Allowed);
    }

    [Fact]
    public void CloudLibraryScan_ComputeFolderRelativePath_AndIsPathUnderRoot()
    {
        Assert.Equal("S01/EP01.mp4",
            CloudLibraryScanService.ComputeFolderRelativePath("/115/短剧", "/115/短剧/S01/EP01.mp4"));
        Assert.True(CloudLibraryScanService.IsPathUnderRoot("/115/短剧", "/115/短剧/S01/EP01.mp4"));
        Assert.False(CloudLibraryScanService.IsPathUnderRoot("/115/短剧", "/115/其它/EP01.mp4"));
    }

    [Fact]
    public async Task LibraryWorkflowService_CloudAllowsStandardLocalFolder_RejectsImported()
    {
        using var service = new LibraryWorkflowService(Database);
        LibraryMutationResult standard = await service.CreateLibraryAsync(new LibraryCommand(
            "Cloud Standard", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115/standard"));
        LibraryMutationResult local = await service.CreateLibraryAsync(new LibraryCommand(
            "Cloud Local", null, true, [], LibraryType: "Local", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115/local"));
        LibraryMutationResult folder = await service.CreateLibraryAsync(new LibraryCommand(
            "Cloud Folder", null, true, [], LibraryType: "Folder", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115/folder"));
        Assert.True(standard.Id > 0);
        Assert.True(local.Id > 0);
        Assert.True(folder.Id > 0);

        await using var verify = new SqliteConnection($"Data Source={Database}");
        await verify.OpenAsync();
        await using var folderCommand = verify.CreateCommand();
        folderCommand.CommandText = "SELECT COALESCE(IsFolder,0),LibraryType FROM Libraries WHERE Id=$id";
        folderCommand.Parameters.AddWithValue("$id", folder.Id);
        await using var folderRow = await folderCommand.ExecuteReaderAsync();
        Assert.True(await folderRow.ReadAsync());
        Assert.Equal(1L, folderRow.GetInt64(0));

        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateLibraryAsync(new LibraryCommand(
            "Cloud Imported", null, true, [], LibraryType: "Imported", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115")));

        string mount = Path.Combine(root, "cloud-mount");
        Directory.CreateDirectory(mount);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateLibraryAsync(new LibraryCommand(
            "Mount Imported", null, true, [new LibraryFolderCommand(mount)], LibraryType: "Imported",
            StorageType: "cloud_mount", RemoteConnectionId: 1, RemoteRootPath: "/115")));
    }

    [Fact]
    public async Task LibraryWorkflowService_UpdateCloudRootMarksOutOfRootMediaFilesMissing()
    {
        using var service = new LibraryWorkflowService(Database);
        LibraryMutationResult created = await service.CreateLibraryAsync(new LibraryCommand(
            "Cloud Root", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115/dirA"));
        await using (var connection = new SqliteConnection($"Data Source={Database}")) {
            await connection.OpenAsync();
            await using var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO Movies(Id,Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES(1,'ROOT-001','Root One',0,'pending',$at,$at,$at),
                      (2,'ROOT-002','Root Two',0,'pending',$at,$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(1,1,$library,'/115/dirA/ROOT-001.mp4','/115/dira/root-001.mp4','ROOT-001.mp4','.mp4',10,'Video','RemoteCloud',1,'Present',$at,$at),
                      (2,2,$library,'/115/dirA/ROOT-002.mp4','/115/dira/root-002.mp4','ROOT-002.mp4','.mp4',10,'Video','RemoteCloud',0,'Present',$at,$at);
                """;
            insert.Parameters.AddWithValue("$library", created.Id);
            insert.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            await insert.ExecuteNonQueryAsync();
        }

        await service.UpdateLibraryAsync(created.Id, new LibraryCommand(
            "Cloud Root", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: 1, RemoteRootPath: "/115/dirB"));

        await using var verify = new SqliteConnection($"Data Source={Database}");
        await verify.OpenAsync();
        await using var check = verify.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$library AND ExistsState='Missing'";
        check.Parameters.AddWithValue("$library", created.Id);
        Assert.Equal(2L, Convert.ToInt64(await check.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task CloudScan_MultiLevelSubfolders_PartialDirectoryFailure_CommitsDiscoveredAndSkipsMissingCleanup()
    {
        var settings = new MetadataProviderSettingsService(Database);
        var connections = new RemoteConnectionService(Database, settings);
        RemoteConnectionDto conn = await connections.CreateAsync(new RemoteConnectionCommand(
            "115 OpenList", "openlist", "http://127.0.0.1:5244", "admin", "secret", "", "/1/11/111", true));
        using var libSvc = new LibraryWorkflowService(Database);
        LibraryMutationResult created = await libSvc.CreateLibraryAsync(new LibraryCommand(
            "115 MultiLevel", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: conn.Id, RemoteRootPath: "/1/11/111"));

        // Seed an existing movie to verify partial scan never marks it Missing
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await using var seed = db.CreateCommand();
            seed.CommandText = """
                INSERT INTO Movies(Id,Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES(10,'KEEP-001','Existing',0,'pending',$at,$at,$at);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(10,10,$lib,'/1/11/111/1111/KEEP-001/KEEP-001.mp4','/1/11/111/1111/keep-001/keep-001.mp4','KEEP-001.mp4','.mp4',5000000,'Video','RemoteCloud',1,'Present',$at,$at);
                """;
            seed.Parameters.AddWithValue("$lib", created.Id);
            seed.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
            await seed.ExecuteNonQueryAsync();
        }

        var fake = new FakeRemoteStorageProvider(path => path switch {
            "/1/11/111" => [new("1111", "/1/11/111/1111", true, 0, null)],
            "/1/11/111/1111" => [
                new("ABC-001", "/1/11/111/1111/ABC-001", true, 0, null),
                new("BAD-DIR", "/1/11/111/1111/BAD-DIR", true, 0, null),
                new("DEF-002", "/1/11/111/1111/DEF-002", true, 0, null),
            ],
            "/1/11/111/1111/ABC-001" => [new("ABC-001.mp4", "/1/11/111/1111/ABC-001/ABC-001.mp4", false, 5_000_000, null)],
            "/1/11/111/1111/BAD-DIR" => throw new HttpRequestException("OpenList 列举目录超时。"),
            "/1/11/111/1111/DEF-002" => [new("DEF-002.mp4", "/1/11/111/1111/DEF-002/DEF-002.mp4", false, 6_000_000, null)],
            _ => [],
        });

        var scanSvc = new CloudLibraryScanService(Database, connections, settings, new MovieNumberExtractor(FindMovieNumberRules()), (_, _) => fake);
        CloudScanImportResult result = await scanSvc.ImportAsync(created.Id, forceRefresh: false, CancellationToken.None, reconcileMissing: true, autoSync: false);

        Assert.Equal(2, result.Added);
        Assert.True(result.Partial);
        Assert.False(result.RateLimited);
        Assert.Equal(0, result.MissingMarked);
        Assert.NotEmpty(result.MissingSkippedReason);

        await using var verify = new SqliteConnection($"Data Source={Database}");
        await verify.OpenAsync();
        await using var countCmd = verify.CreateCommand();
        countCmd.CommandText = "SELECT COUNT(*) FROM MediaFiles WHERE LibraryId=$lib AND ExistsState='Present'";
        countCmd.Parameters.AddWithValue("$lib", created.Id);
        Assert.Equal(3L, Convert.ToInt64(await countCmd.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task CloudScan_RateLimitMidWalk_ImmediatelyStopsSiblingRequests_AndCommitsPartial()
    {
        var settings = new MetadataProviderSettingsService(Database);
        var connections = new RemoteConnectionService(Database, settings);
        RemoteConnectionDto conn = await connections.CreateAsync(new RemoteConnectionCommand(
            "115 RateLimit", "openlist", "http://127.0.0.1:5244", "admin", "secret", "", "/111", true));
        using var libSvc = new LibraryWorkflowService(Database);
        LibraryMutationResult created = await libSvc.CreateLibraryAsync(new LibraryCommand(
            "115 RL", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: conn.Id, RemoteRootPath: "/111"));

        var visited = new List<string>();
        var fake = new FakeRemoteStorageProvider(path => {
            visited.Add(path);
            return path switch {
                "/111" => [
                    new("01-OK", "/111/01-OK", true, 0, null),
                    new("02-RL", "/111/02-RL", true, 0, null),
                    new("03-SHOULD-NOT-VISIT", "/111/03-SHOULD-NOT-VISIT", true, 0, null),
                    new("04-SHOULD-NOT-VISIT", "/111/04-SHOULD-NOT-VISIT", true, 0, null),
                ],
                "/111/01-OK" => [new("OK-001.mp4", "/111/01-OK/OK-001.mp4", false, 5_000_000, null)],
                "/111/02-RL" => throw new RemoteRateLimitException(429, "115 请求过于频繁，触发限流。"),
                _ => [],
            };
        });

        var scanSvc = new CloudLibraryScanService(Database, connections, settings, new MovieNumberExtractor(FindMovieNumberRules()), (_, _) => fake);
        CloudScanImportResult result = await scanSvc.ImportAsync(created.Id, forceRefresh: false, CancellationToken.None, reconcileMissing: true, autoSync: false);

        Assert.Equal(1, result.Added);
        Assert.True(result.Partial);
        Assert.True(result.RateLimited);
        Assert.DoesNotContain("/111/03-SHOULD-NOT-VISIT", visited);
        Assert.DoesNotContain("/111/04-SHOULD-NOT-VISIT", visited);
    }

    [Fact]
    public void CloudScan_ShouldReadNextPage_ShortIntermediatePages_UsesCumulativeSeenCount()
    {
        // OpenList may return 100 entries when pageSize=200 and total=450:
        // after 3 pages (seen=300 < 450), pageNumber*pageSize=600>=450 would falsely stop without cumulative seen count.
        Assert.True(CloudLibraryScanService.ShouldReadNextPage(3, 200, 100, 450, 300, seenEntriesInDirectory: 300));
        Assert.False(CloudLibraryScanService.ShouldReadNextPage(5, 200, 50, 450, 450, seenEntriesInDirectory: 450));
        Assert.True(CloudLibraryScanService.ShouldReadNextPage(1, 200, 200, 10_000, 6_600, seenEntriesInDirectory: 200));
        Assert.False(CloudLibraryScanService.ShouldReadNextPage(1, 200, 200, 10_000, CloudLibraryScanService.MaxScanFiles, seenEntriesInDirectory: 200));
    }

    [Fact]
    public async Task CloudScan_ReportsRealTimeProgressDuringWalk()
    {
        var settings = new MetadataProviderSettingsService(Database);
        var connections = new RemoteConnectionService(Database, settings);
        RemoteConnectionDto conn = await connections.CreateAsync(new RemoteConnectionCommand(
            "115 Progress", "openlist", "http://127.0.0.1:5244", "admin", "secret", "", "/111", true));
        using var libSvc = new LibraryWorkflowService(Database);
        LibraryMutationResult created = await libSvc.CreateLibraryAsync(new LibraryCommand(
            "115 Progress Lib", null, true, [], LibraryType: "Standard", StorageType: "remote_cloud",
            RemoteConnectionId: conn.Id, RemoteRootPath: "/111"));

        var fake = new FakeRemoteStorageProvider(path => path switch {
            "/111" => [new("A", "/111/A", true, 0, null)],
            "/111/A" => [new("VID-001.mp4", "/111/A/VID-001.mp4", false, 5_000_000, null)],
            _ => [],
        });

        var reports = new List<CloudScanProgress>();
        var scanSvc = new CloudLibraryScanService(Database, connections, settings, new MovieNumberExtractor(FindMovieNumberRules()), (_, _) => fake);
        await scanSvc.ImportAsync(created.Id, forceRefresh: false, CancellationToken.None, reconcileMissing: false, autoSync: false,
            onProgress: (p, _) => { reports.Add(p); return Task.CompletedTask; });

        Assert.NotEmpty(reports);
        Assert.True(reports.Last().ScannedDirectories >= 2);
        Assert.Equal(1, reports.Last().DiscoveredVideos);
    }

    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent) {
            string file = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("movie-number-rules.json not found");
    }

    private sealed class FakeRemoteStorageProvider(Func<string, IReadOnlyList<RemoteDirectoryEntry>> listHandler) : IRemoteStorageProvider
    {
        public Task<RemoteConnectionTestResultDto> TestAsync(RemoteStorageContext context, CancellationToken token) =>
            Task.FromResult(new RemoteConnectionTestResultDto(true, "ok", 1));

        public Task<RemoteDirectoryPage> ListAsync(RemoteStorageContext context, string path, int page, int pageSize, bool refresh, CancellationToken token)
        {
            IReadOnlyList<RemoteDirectoryEntry> items = page == 1 ? listHandler(path) : [];
            return Task.FromResult(new RemoteDirectoryPage(path, items, items.Count, page, pageSize, !refresh));
        }

        public Task<RemotePlaybackInfo> ResolvePlaybackAsync(RemoteStorageContext context, string path, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<RemoteReadResult> OpenReadAsync(RemoteStorageContext context, string path, string? range, CancellationToken token) =>
            throw new NotSupportedException();

        public Task DeleteFileAsync(RemoteStorageContext context, string path, CancellationToken token) =>
            throw new NotSupportedException();
    }
}

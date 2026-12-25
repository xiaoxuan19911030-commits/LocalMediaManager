using System.Net.Sockets;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class Dev368V1Tests
{
    [Fact]
    public async Task ActorProfileSorting_SupportsSixDimensions_WithMissingSinkingToBottom()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-dev368v1-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string dbPath = Path.Combine(tempDir, "test.db");
        try {
            await using (var conn = new SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE Actors (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        Name TEXT NOT NULL,
                        NormalizedName TEXT NOT NULL,
                        Alias TEXT,
                        BirthDate TEXT,
                        HeightCm INTEGER,
                        Cup TEXT,
                        Measurements TEXT,
                        Source TEXT NOT NULL DEFAULT 'Scraper',
                        CategoryId INTEGER,
                        CreatedAt TEXT NOT NULL,
                        UpdatedAt TEXT NOT NULL
                    );
                    CREATE TABLE Movies (Id INTEGER PRIMARY KEY AUTOINCREMENT, Title TEXT);
                    CREATE TABLE MediaFiles (Id INTEGER PRIMARY KEY AUTOINCREMENT, MovieId INTEGER, LibraryId INTEGER, IsPrimary INTEGER, MediaType TEXT, ExistsState TEXT);
                    CREATE TABLE MovieActors (MovieId INTEGER, ActorId INTEGER, RoleName TEXT DEFAULT '');
                    INSERT INTO Actors(Name,NormalizedName,BirthDate,HeightCm,Cup,Measurements,CreatedAt,UpdatedAt)
                    VALUES
                        ('YoungSmall','youngsmall','2002-05-10',155,'C','B82 / W56 / H84','2026-01-01','2026-01-01'),
                        ('OldTall','oldtall','1992-03-01',170,'F','B92 / W60 / H90','2026-01-01','2026-01-01'),
                        ('MidCurve','midcurve','1998-08-20',162,'H','B98 / W54 / H95','2026-01-01','2026-01-01'),
                        ('NoProfile','noprofile',NULL,NULL,NULL,NULL,'2026-01-01','2026-01-01');
                    """;
                await cmd.ExecuteNonQueryAsync();
            }
            ProductReader.InvalidateReadCache();

            var ageAsc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "age:asc", 20, 0);
            Assert.Equal(["YoungSmall", "MidCurve", "OldTall", "NoProfile"], ageAsc.Items.Select(i => i.Name).ToArray());

            var ageDesc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "age:desc", 20, 0);
            Assert.Equal(["OldTall", "MidCurve", "YoungSmall", "NoProfile"], ageDesc.Items.Select(i => i.Name).ToArray());

            var heightAsc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "height:asc", 20, 0);
            Assert.Equal(["YoungSmall", "MidCurve", "OldTall", "NoProfile"], heightAsc.Items.Select(i => i.Name).ToArray());

            var cupDesc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "cup:desc", 20, 0);
            Assert.Equal(["MidCurve", "OldTall", "YoungSmall", "NoProfile"], cupDesc.Items.Select(i => i.Name).ToArray());

            var bustDesc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "bust:desc", 20, 0);
            Assert.Equal(["MidCurve", "OldTall", "YoungSmall", "NoProfile"], bustDesc.Items.Select(i => i.Name).ToArray());

            var waistAsc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "waist:asc", 20, 0);
            Assert.Equal(["MidCurve", "YoungSmall", "OldTall", "NoProfile"], waistAsc.Items.Select(i => i.Name).ToArray());

            var hipDesc = await ProductReader.ReadEntitiesPageAsync(dbPath, "http://127.0.0.1:47831", "actors", "", "hip:desc", 20, 0);
            Assert.Equal(["MidCurve", "OldTall", "YoungSmall", "NoProfile"], hipDesc.Items.Select(i => i.Name).ToArray());
        } finally {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task Socks5Proxy_IsAcceptedInSettings_AutoProxy_AndRelay()
    {
        var clean = MetadataProviderSettingsService.NormalizeNetwork(new("Manual", "socks5://127.0.0.1:10808"));
        Assert.Equal("Manual", clean.ProxyMode);
        Assert.Equal("socks5://127.0.0.1:10808", clean.ProxyUrl);

        var resolver = new AutoProxyResolver();
        var resolved = await resolver.ResolveAsync(clean);
        Assert.Equal("ManualProxy", resolved.EffectiveChannel);
        Assert.Equal("socks5", resolved.ProxyUri?.Scheme);
        Assert.Equal(10808, resolved.ProxyUri?.Port);

        var relay = new LocalProxyRelayService(() => Task.FromResult(clean), null, null, false, resolver);
        var (proxyUri, _) = await relay.ResolveUpstreamProxyAsync(new Uri("https://www.google.com/"), "www.google.com");
        Assert.NotNull(proxyUri);
        Assert.Equal("socks5", proxyUri!.Scheme);
        Assert.Equal(10808, proxyUri.Port);
    }

    [Fact]
    public void AutoProxyResolver_SelfRelayProtection_BlocksObservedLanIp()
    {
        AutoProxyResolver.Shared.RecordRequestHost("192.168.88.55");
        Assert.True(AutoProxyResolver.IsSelfRelayUri(new Uri("http://192.168.88.55:47839")));
        Assert.False(AutoProxyResolver.IsSelfRelayUri(new Uri("http://192.168.88.55:7890")));
    }

    [Fact]
    public void BridgeErrorText_TranslatesRawEnglishExceptions_AndPreservesChinese()
    {
        Assert.Contains("地址格式无效", BridgeErrorText.Describe(new UriFormatException("Invalid URI: The format of the URI could not be determined.")));
        Assert.Contains("拒绝连接", BridgeErrorText.Describe(new SocketException((int)SocketError.ConnectionRefused)));
        Assert.Contains("安全连接", BridgeErrorText.TranslateMessage("The SSL connection could not be established"));
        Assert.Equal("已经是中文业务提示。", BridgeErrorText.Describe(new InvalidOperationException("已经是中文业务提示。")));
    }

    [Fact]
    public async Task LocalSidecarImport_IncludesFolderLibraryMovies()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-folder-sidecar-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string mediaDir = Path.Combine(tempDir, "folder", "SetA");
        Directory.CreateDirectory(mediaDir);
        string videoPath = Path.Combine(mediaDir, "ep01.mp4");
        string nfoPath = Path.Combine(mediaDir, "ep01.nfo");
        await File.WriteAllBytesAsync(videoPath, new byte[64]);
        await File.WriteAllTextAsync(nfoPath, "<movie><title>合集A 第一集</title></movie>");
        string dbPath = Path.Combine(tempDir, "data", "LocalMediaManager.db");
        string imgRoot = Path.Combine(tempDir, "MediaStorage");
        Directory.CreateDirectory(imgRoot);
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(tempDir);
            await using (var conn = new SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO Libraries(Id,Name,LibraryType,IsEnabled,IsFolder,IsReadOnlySidecar,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'FolderLib','Local',1,1,0,'Online','2026-01-01','2026-01-01');
                    INSERT INTO Movies(Id,Code,Title,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,'','ep01',0,'2026-01-01','2026-01-01');
                    INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,IsPrimary,MediaType,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,1,$vp,$vp,'ep01.mp4',1,'Video','Present','2026-01-01','2026-01-01');
                    """;
                cmd.Parameters.AddWithValue("$vp", videoPath);
                await cmd.ExecuteNonQueryAsync();
            }
            var resolver = new MediaStoragePathResolver(dbPath, imgRoot);
            var health = new MetadataHealthAnalysisService(dbPath, resolver);
            var writer = new MetadataWriteService(dbPath);
            var logs = new TaskLogService(dbPath);
            var svc = new LocalSidecarImportService(dbPath, resolver, writer, health, logs);
            var preview = await svc.PreviewAsync(new SidecarImportOptionsCommand(LibraryId: 1, ImportNfo: true, ImportImages: false, ImportExtrafanart: false, OverwriteExisting: false));
            Assert.Equal(1, preview.Counts.ReadyMovies);
            Assert.Equal(1, preview.Counts.NfoMatchedCount);
        } finally {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task VideoSubtitleService_RelocatesRootLooseSubtitle_EvenWhenRootHasLooseVideo_Issue35()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-sub-issue35-{Guid.NewGuid():N}");
        string libRoot = Path.Combine(tempDir, "media");
        string catADir = Path.Combine(libRoot, "CatA", "HMN-849");
        string catBDir = Path.Combine(libRoot, "CatB", "SSIS-101");
        string storageRoot = Path.Combine(tempDir, "MediaStorage");
        Directory.CreateDirectory(catADir);
        Directory.CreateDirectory(catBDir);
        Directory.CreateDirectory(storageRoot);

        string looseRootVideo = Path.Combine(libRoot, "AAA-001.mp4");
        string nestedScrapedVideo = Path.Combine(catADir, "HMN-849.mp4");
        string nestedUnscrapedVideo = Path.Combine(catBDir, "SSIS-101.mp4");
        string rootSubForHmn = Path.Combine(libRoot, "HMN-849.srt");
        string rootSubForSsis = Path.Combine(libRoot, "SSIS-101.zh.srt");
        string rootSubUnmatched = Path.Combine(libRoot, "NO-MATCH-999.srt");
        string subdirGenericSub = Path.Combine(catADir, "chinese.srt");
        string subdirWrongCodeSub = Path.Combine(catADir, "OTHER-777.srt");
        await File.WriteAllBytesAsync(looseRootVideo, new byte[64]);
        await File.WriteAllBytesAsync(nestedScrapedVideo, new byte[64]);
        await File.WriteAllBytesAsync(nestedUnscrapedVideo, new byte[64]);
        await File.WriteAllTextAsync(rootSubForHmn, "1\n00:00:01,000 --> 00:00:03,000\nHMN subtitle\n");
        await File.WriteAllTextAsync(rootSubForSsis, "1\n00:00:01,000 --> 00:00:03,000\nSSIS subtitle\n");
        await File.WriteAllTextAsync(rootSubUnmatched, "1\n00:00:01,000 --> 00:00:03,000\nUnmatched root sub\n");
        await File.WriteAllTextAsync(subdirGenericSub, "1\n00:00:01,000 --> 00:00:03,000\nGeneric chinese sub\n");
        await File.WriteAllTextAsync(subdirWrongCodeSub, "1\n00:00:01,000 --> 00:00:03,000\nWrong code sub in subdir\n");

        string dbPath = Path.Combine(tempDir, "data", "LocalMediaManager.db");
        try {
            await DatabaseUpgradeRunner.InitializeFreshAsync(tempDir);
            await using (var conn = new SqliteConnection($"Data Source={dbPath}")) {
                await conn.OpenAsync();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO Libraries(Id,Name,LibraryType,StorageType,IsEnabled,IsFolder,IsReadOnlySidecar,AvailabilityStatus,CreatedAt,UpdatedAt)
                      VALUES(1,'Main','Standard','local',1,0,0,'Online','2026-01-01','2026-01-01');
                    INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt)
                      VALUES(1,1,$root,$root,1,'2026-01-01','2026-01-01');
                    INSERT INTO Movies(Id,Code,Title,DurationSeconds,CreatedAt,UpdatedAt) VALUES
                      (1,'AAA-001','Loose root video',0,'2026-01-01','2026-01-01'),
                      (2,'HMN-849','Nested scraped movie',0,'2026-01-01','2026-01-01'),
                      (3,'','Nested unscraped movie',0,'2026-01-01','2026-01-01');
                    INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,IsPrimary,MediaType,ExistsState,CreatedAt,UpdatedAt) VALUES
                      (1,1,1,$v1,$v1,'AAA-001.mp4',1,'Video','Present','2026-01-01','2026-01-01'),
                      (2,2,1,$v2,$v2,'HMN-849.mp4',1,'Video','Present','2026-01-01','2026-01-01'),
                      (3,3,1,$v3,$v3,'SSIS-101.mp4',1,'Video','Present','2026-01-01','2026-01-01');
                    """;
                cmd.Parameters.AddWithValue("$root", libRoot);
                cmd.Parameters.AddWithValue("$v1", looseRootVideo);
                cmd.Parameters.AddWithValue("$v2", nestedScrapedVideo);
                cmd.Parameters.AddWithValue("$v3", nestedUnscrapedVideo);
                await cmd.ExecuteNonQueryAsync();
            }

            var resolver = new MediaStoragePathResolver(dbPath, storageRoot);
            var subtitleSvc = new VideoSubtitleService(dbPath, new FfmpegLocator(dbPath, tempDir), new FfmpegPluginSettingsService(dbPath), new ResourceAccessTicketService(), resolver);

            // Default OFF: neither root loose subtitles nor subdir sidecars are moved
            SubtitleAutoManageSummary defaultSummary = await subtitleSvc.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);
            Assert.Equal(0, defaultSummary.Moved);
            Assert.Equal(0, defaultSummary.Copied);
            Assert.True(File.Exists(rootSubForHmn));
            Assert.True(File.Exists(rootSubForSsis));
            Assert.True(File.Exists(subdirGenericSub));

            // Enable per-library move switch -> moves matched loose & subdir subtitles while still blocking unmatched/foreign ones
            await using (var enableConn = new SqliteConnection($"Data Source={dbPath}")) {
                await enableConn.OpenAsync();
                await using var tx = await enableConn.BeginTransactionAsync();
                await LibraryMoveExternalSubtitlesStore.SetEnabledAsync(enableConn, tx, 1, true);
                await tx.CommitAsync();
            }
            SqliteConnection.ClearAllPools();

            SubtitleAutoManageSummary summary = await subtitleSvc.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);

            Assert.Equal(3, summary.Moved);
            Assert.Equal(0, summary.Failed);
            Assert.False(File.Exists(rootSubForHmn));
            Assert.False(File.Exists(rootSubForSsis));
            Assert.True(File.Exists(rootSubUnmatched)); // Must NOT be stolen by loose root video AAA-001
            Assert.False(File.Exists(subdirGenericSub)); // Generic uncoded sub in dedicated movie folder STILL attaches
            Assert.True(File.Exists(subdirWrongCodeSub)); // Foreign coded sub in dedicated movie folder must NOT be stolen

            string hmnSubDir = await resolver.ResolveMovieSubtitleDirectoryAsync(2);
            string ssisSubDir = await resolver.ResolveMovieSubtitleDirectoryAsync(3);
            string aaaSubDir = await resolver.ResolveMovieSubtitleDirectoryAsync(1);
            Assert.True(File.Exists(Path.Combine(hmnSubDir, "HMN-849.srt")));
            Assert.True(File.Exists(Path.Combine(hmnSubDir, "chinese.srt")));
            Assert.False(File.Exists(Path.Combine(hmnSubDir, "OTHER-777.srt")));
            Assert.True(File.Exists(Path.Combine(ssisSubDir, "SSIS-101.zh.srt")));
            Assert.False(Directory.Exists(aaaSubDir) && Directory.EnumerateFiles(aaaSubDir).Any());
        } finally {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public void MetadataProviderSettings_RejectsSelfRelayProxyUrlOnSave()
    {
        var ex = Assert.Throws<ArgumentException>(() =>
            MetadataProviderSettingsService.NormalizeNetwork(new ProviderNetworkSettingsDto("Manual", "http://127.0.0.1:47839", "", "", "")));
        Assert.Contains("47839", ex.Message);

        var exHost = Assert.Throws<ArgumentException>(() =>
            MetadataProviderSettingsService.NormalizeNetwork(new ProviderNetworkSettingsDto("Manual", $"http://{Environment.MachineName}:47839", "", "", "")));
        Assert.Contains("47839", exHost.Message);
    }

    [Fact]
    public void IsInternalHost_HandlesPublicIpv6_AndIpv4MappedPrivateIpv6()
    {
        Assert.False(ProviderHttpClients.IsInternalHost("2001:db8::1"));
        Assert.False(ProviderHttpClients.IsInternalHost("[2606:4700:4700::1111]"));
        Assert.True(ProviderHttpClients.IsInternalHost("::ffff:192.168.1.1"));
        Assert.True(ProviderHttpClients.IsInternalHost("::ffff:127.0.0.1"));
        Assert.True(ProviderHttpClients.IsInternalHost("fe80::1"));
        Assert.True(ProviderHttpClients.IsInternalHost("fc00::1"));
        Assert.True(ProviderHttpClients.IsInternalHost("nas-box"));
    }

    [Fact]
    public async Task ProxyCredentials_ExtractedStrippedFromDisplay_AndColonUsernamePreservedForSocks5()
    {
        ProviderNetworkSettingsDto normalized = MetadataProviderSettingsService.NormalizeNetwork(
            new ProviderNetworkSettingsDto("Manual", "socks5://alice:s3cret@127.0.0.1:10808", "", "", ""));
        Assert.Equal("socks5://127.0.0.1:10808", normalized.ProxyUrl);
        Assert.Equal("alice", normalized.Username);
        Assert.Equal("s3cret", normalized.Password);
        Assert.DoesNotContain("s3cret", AutoProxyResolver.FormatProxyDisplay(new Uri("http://alice:s3cret@127.0.0.1:7890")));

        // Username containing ':' must be preserved directly for SOCKS5 handshake
        var colonNet = new ProviderNetworkSettingsDto("Manual", "socks5://127.0.0.1:10808", "user:colon", "p@ss:word", "");
        var relay = new LocalProxyRelayService(() => Task.FromResult(colonNet));
        var (proxy, _, user, pass) = await relay.ResolveUpstreamProxyWithCredentialsAsync(new Uri("https://example.com/"), "example.com");
        Assert.NotNull(proxy);
        Assert.Equal("user:colon", user);
        Assert.Equal("p@ss:word", pass);
    }

    [Fact]
    public void BridgeErrorText_HandlesChinesePathFileNotFound_AndNonSslAuthFailure()
    {
        string fnf = BridgeErrorText.Describe(new FileNotFoundException(@"Could not find file 'D:\电影\ABC-123.mp4'."));
        Assert.Contains("文件不存在", fnf);
        string auth = BridgeErrorText.TranslateMessage("Authentication failed");
        Assert.Contains("身份认证失败", auth);
        Assert.DoesNotContain("SSL", auth);

        // P2-2: proxy tunnel / SOCKS auth / unreachable network produce Chinese guidance
        var socksAuth = new HttpRequestException(
            "An error occurred while establishing a connection to the proxy tunnel.",
            new IOException("Socks server failed to authenticate."));
        Assert.Contains("代理认证失败", BridgeErrorText.DescribeProxyOrNetworkError(socksAuth, viaProxy: true));

        var unreachable = new HttpRequestException(
            "Network is unreachable",
            new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.NetworkUnreachable));
        Assert.Contains("代理地址不可达", BridgeErrorText.DescribeProxyOrNetworkError(unreachable, viaProxy: true));
    }

    [Fact]
    public void DiscoverSidecarSubtitles_EnforcesLibraryRootForeignCodeAndZeroByteGuards()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-p1-1-sub-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            // Case 1: Library root with single video + unrelated subtitle + 0-byte subtitle
            string rootVideo = Path.Combine(tempDir, "AAA-001.mp4");
            File.WriteAllBytes(rootVideo, [1, 2, 3, 4]);
            File.WriteAllText(Path.Combine(tempDir, "NO-MATCH-999.srt"), "1\n00:00:01,000 --> 00:00:02,000\nWrong\n");
            File.WriteAllBytes(Path.Combine(tempDir, "HMN-849.empty.srt"), []);
            File.WriteAllBytes(Path.Combine(tempDir, "AAA-001.empty.srt"), []);
            File.WriteAllText(Path.Combine(tempDir, "chinese.srt"), "1\n00:00:01,000 --> 00:00:02,000\nGeneric\n");

            IReadOnlyList<DiscoveredSubtitleFile> rootTracks = VideoSubtitleService.DiscoverSidecarSubtitles(rootVideo, "AAA-001", isLibraryRoot: true);
            Assert.Empty(rootTracks);

            // Case 2: Dedicated movie subfolder with single video + generic subtitle + foreign-coded subtitle + 0-byte subtitle
            string subDir = Path.Combine(tempDir, "HMN-849");
            Directory.CreateDirectory(subDir);
            string movieVideo = Path.Combine(subDir, "HMN-849.mp4");
            File.WriteAllBytes(movieVideo, [1, 2, 3, 4]);
            File.WriteAllText(Path.Combine(subDir, "chinese.srt"), "1\n00:00:01,000 --> 00:00:02,000\nOK\n");
            File.WriteAllText(Path.Combine(subDir, "OTHER-777.srt"), "1\n00:00:01,000 --> 00:00:02,000\nWrong movie\n");
            File.WriteAllBytes(Path.Combine(subDir, "HMN-849.empty.srt"), []);

            IReadOnlyList<DiscoveredSubtitleFile> subTracks = VideoSubtitleService.DiscoverSidecarSubtitles(movieVideo, "HMN-849", isLibraryRoot: false);
            Assert.Single(subTracks);
            Assert.Equal("chinese.srt", subTracks[0].FileName);

            // Case 3: Dedicated movie subfolder after generic subtitle was moved away, leaving only OTHER-777.srt
            File.Delete(Path.Combine(subDir, "chinese.srt"));
            IReadOnlyList<DiscoveredSubtitleFile> afterMoveTracks = VideoSubtitleService.DiscoverSidecarSubtitles(movieVideo, "HMN-849", isLibraryRoot: false);
            Assert.Empty(afterMoveTracks);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }

    [Fact]
    public async Task AutoProxyResolver_ManualMode_ActuallyProbesAndReportsFailureForBadAuthOrDeadPort()
    {
        bool probed = false;
        var okResolver = new AutoProxyResolver(
            probeViaProxyAsync: (uri, creds, _) =>
            {
                probed = true;
                Assert.Equal(18108, uri.Port);
                Assert.NotNull(creds);
                return Task.FromResult(new AutoProxyProbeOutcome(true, 18, "HTTP 204"));
            });
        var manualNet = new ProviderNetworkSettingsDto("Manual", "socks5://127.0.0.1:18108", "alice", "good");
        AutoProxyResolution ok = await okResolver.ResolveAsync(manualNet, forceRefresh: true);
        Assert.True(probed);
        Assert.Equal("ManualProxy", ok.EffectiveChannel);
        Assert.False(ok.AllProbesFailed);
        Assert.Equal("selected", ok.Status.Steps[0].Status);

        var badAuthResolver = new AutoProxyResolver(
            probeViaProxyAsync: (_, _, _) =>
                Task.FromResult(new AutoProxyProbeOutcome(false, 4, "代理认证失败，请检查代理用户名和密码。")));
        AutoProxyResolution bad = await badAuthResolver.ResolveAsync(manualNet with { Password = "wrong" }, forceRefresh: true);
        Assert.Equal("ManualProxy", bad.EffectiveChannel);
        Assert.True(bad.AllProbesFailed);
        Assert.Equal("failed", bad.Status.Steps[0].Status);
        Assert.Contains("代理认证失败", bad.Status.Summary);
        Assert.NotNull(bad.ProxyUri);
    }

    [Fact]
    public async Task ProviderNetworkDiagnostics_ManualDeadPort_ReturnsChineseCauseWithTraceDetail()
    {
        // Bind an ephemeral port and immediately close it so we get a guaranteed unused loopback port
        using var probeSocket = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        probeSocket.Start();
        int deadPort = ((System.Net.IPEndPoint)probeSocket.LocalEndpoint).Port;
        probeSocket.Stop();

        var deadManual = new ProviderNetworkSettingsDto("Manual", $"http://127.0.0.1:{deadPort}");
        string msg = await ProviderNetworkDiagnostics.ProbeHttpAsync(
            "JavBus",
            new Uri("https://www.javbus.com/"),
            timeoutSeconds: 5,
            configure: null,
            token: CancellationToken.None,
            network: deadManual);

        Assert.Contains("代理", msg);
        Assert.Contains("诊断详情：JavBus network trace", msg);
    }

    [Fact]
    public void NormalizeNetwork_OverridesStalePasswordWithEmbeddedUrlCredentialsAndClearsOnEmptyUrl()
    {
        // Embedded URL credentials MUST override previously stored credentials (Item 23)
        ProviderNetworkSettingsDto updated = MetadataProviderSettingsService.NormalizeNetwork(
            new ProviderNetworkSettingsDto("Manual", "socks5://qauser:newpass@127.0.0.1:18108", "qauser", "oldpass", ""));
        Assert.Equal("socks5://127.0.0.1:18108", updated.ProxyUrl);
        Assert.Equal("qauser", updated.Username);
        Assert.Equal("newpass", updated.Password);

        // Clearing proxy URL MUST also clear stale credentials
        ProviderNetworkSettingsDto cleared = MetadataProviderSettingsService.NormalizeNetwork(
            new ProviderNetworkSettingsDto("System", "", "qauser", "newpass", ""));
        Assert.Equal("", cleared.ProxyUrl);
        Assert.Equal("", cleared.Username);
        Assert.Equal("", cleared.Password);
    }

    [Fact]
    public void DiscoverSidecarSubtitles_AllowsGenericSubtitleInMultiPartSingleMovieFolderWhileBlockingForeignCode()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), $"lmm-multipart-sub-{Guid.NewGuid():N}");
        string movieDir = Path.Combine(tempDir, "AAA-001");
        Directory.CreateDirectory(movieDir);
        try
        {
            string cd1 = Path.Combine(movieDir, "AAA-001 - 字幕.mp4");
            string cd2 = Path.Combine(movieDir, "AAA-001 - CD2.mp4");
            File.WriteAllBytes(cd1, [1, 2, 3, 4]);
            File.WriteAllBytes(cd2, [5, 6, 7, 8]);
            File.WriteAllText(Path.Combine(movieDir, "chinese.srt"), "1\n00:00:01,000 --> 00:00:02,000\nGeneric OK\n");
            File.WriteAllText(Path.Combine(movieDir, "OTHER-777.srt"), "1\n00:00:01,000 --> 00:00:02,000\nForeign\n");

            IReadOnlyList<DiscoveredSubtitleFile> tracks = VideoSubtitleService.DiscoverSidecarSubtitles(cd1, "AAA-001", isLibraryRoot: false);
            Assert.Single(tracks);
            Assert.Equal("chinese.srt", tracks[0].FileName);
        }
        finally
        {
            try { Directory.Delete(tempDir, true); } catch { }
        }
    }
}

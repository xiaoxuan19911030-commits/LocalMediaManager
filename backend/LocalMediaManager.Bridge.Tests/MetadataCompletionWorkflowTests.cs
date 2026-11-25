using System.Collections.Concurrent;
using System.Net;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MetadataCompletionWorkflowTests : IAsyncLifetime
{
    private const string LegacyManualHeader = "MovieId,Number,Result,StillMissing,Title,ReleaseDate,Studio,Actors,Genres,Director,Series,Description,PosterUrl,FanartUrl,Notes";
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-metadata-completion-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "test.db");
    private string Storage => Path.Combine(root, "MediaStorage");
    private string Video => Path.Combine(root, "media", "SONE-001.mp4");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Database)!);
        Directory.CreateDirectory(Storage);
        Write(Video);
        await using SqliteConnection connection = new($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0012_MediaStorageSettings.sql", "0013_DirectorMetadata.sql", "0015_LibraryTypesAndLocalMedia.sql",
            "0027_TaskHistoryDismissals.sql",
        }) await ExecuteAsync(connection, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file)));
        string at = Now();
        await ExecuteAsync(connection, """
            INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType)
            VALUES(1,'Standard',1,0,$at,$at,'Standard'),(2,'Local',1,1,$at,$at,'Local');
            INSERT INTO Movies(Id,Code,Title,Description,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
            VALUES(1,'SONE-001','Existing title','Existing description','2026-01-01',3600,0,'pending','Test',$at,$at);
            """, ("$at", at));
        await InsertMediaAsync(connection, 1, 1, Video, at);
        await ExecuteAsync(connection, """
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES
            ('metadata.javbus.enabled','true','boolean',$at),
            ('metadata.metatube.enabled','true','boolean',$at),
            ('metadata.mdcNg.enabled','false','boolean',$at)
            ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,UpdatedAt=excluded.UpdatedAt;
            """, ("$at", at));
    }

    [Fact]
    public async Task DryRunPerformsNoProviderCallsAndWritesNoMetadata()
    {
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]));
        MetadataCompletionPreview preview = await ScanAsync(CreateService(provider), Only("Actors"));

        Assert.Equal("PreviewReady", preview.Status);
        Assert.Empty(provider.Calls);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors"));
        Assert.Equal("Existing description", await TextAsync("SELECT Description FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task DryRunWithoutEligibleItemsEndsAsNoResult()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        MetadataCompletionPreview preview = await ScanAsync(service, Only("ReleaseDate"));

        Assert.Equal("NoResult", preview.Status);
        Assert.Equal("NoResult", preview.Stage);
        Assert.False(preview.CanExecute);
        Assert.Empty(preview.Items);
        MetadataCompletionExportResult report = await service.ExportAsync(preview.TaskId);
        Assert.True(File.Exists(report.CsvPath));
    }

    [Fact]
    public async Task PendingCompletionCanBeCancelledButReadyPlanCannot()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        var commands = new TaskCommandService(Database, null!, null!, null!, null!, null!, null!, null!, completion: service);
        MetadataCompletionLaunchResult pending = await service.StartDryRunAsync(Only("Actors"));
        Assert.Equal("Cancelled", (await commands.CancelAsync(pending.TaskId)).Status);
        await service.ProcessPendingOnceAsync();
        Assert.Equal("Cancelled", (await service.GetAsync(pending.TaskId)).Status);

        MetadataCompletionPreview ready = await ScanAsync(service, Only("Actors"));
        Assert.Equal("PreviewReady", ready.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => commands.CancelAsync(ready.TaskId));
        Assert.Equal("PreviewReady", (await service.GetAsync(ready.TaskId)).Status);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors"));
    }

    [Fact]
    public async Task RunningCompletionCancelStaysCancelledAfterWorkerStops()
    {
        var started = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"])) {
            FirstCallStarted = started, ReleaseFirstCall = release,
        };
        MetadataCompletionWorkflow service = CreateService(provider);
        MetadataCompletionPreview preview = await ScanAsync(service, Only("Actors"));
        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.StartAsync(CancellationToken.None);
        try {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("Cancelled", (await service.CancelAsync(preview.TaskId)).Status);
            release.TrySetResult(true);
            for (int i = 0; i < 20 && service.IsExecuting(preview.TaskId); i++) await Task.Delay(50);
        } finally { release.TrySetResult(true); await service.StopAsync(CancellationToken.None); }

        Assert.Equal("Cancelled", (await service.GetAsync(preview.TaskId)).Status);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors"));
    }

    [Fact]
    public async Task CapabilityRoutesActorsToJavBusFirst()
    {
        MetadataCompletionPreview preview = await ScanAsync(CreateService(new FakeProviderClient(null)), Only("Actors"));

        MetadataCompletionItem item = Assert.Single(preview.Items, value => value.MovieId == 1);
        Assert.Equal("JavBus", item.ProviderPlan[0]);
        Assert.Contains("Actors", preview.Capabilities.Single(value => value.Provider == "JavBus").Fields);
    }

    [Fact]
    public async Task RepairPlanIncludesOtherEnabledSourcesAfterConfiguredPriority()
    {
        MetadataCompletionScanCommand options = Only("Poster") with {
            ProviderPriorities = new Dictionary<string, IReadOnlyList<string>> { ["Poster"] = ["MetaTube"] }
        };
        MetadataCompletionPreview preview = await ScanAsync(CreateService(new FakeProviderClient(null)), options);
        MetadataCompletionItem item = Assert.Single(preview.Items, value => value.MovieId == 1);
        Assert.Equal("MetaTube", item.ProviderPlan[0]);
        Assert.Contains("JavBus", item.ProviderPlan);
    }

    [Fact]
    public async Task UnavailableSourceDoesNotBecomeFinalNoData()
    {
        var provider = new FakeProviderClient(null) {
            ErrorForProvider = source => source == "JavBus"
                ? new HttpRequestException("source unavailable") : null
        };
        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(provider), Only("Actors"));

        MetadataCompletionItem item = Assert.Single(completed.Items);
        Assert.Equal("Failed", item.Status);
        Assert.Equal("Network", item.FailureCategory);
        Assert.Contains("尚不能认定所有来源无可用结果", item.Reason);
        Assert.Equal(3, provider.Calls.Count(source => source == "JavBus"));
    }

    [Fact]
    public async Task SourceDisabledAfterDryRunIsSkippedWithoutCallingProvider()
    {
        var provider = new FakeProviderClient(null);
        MetadataCompletionWorkflow service = CreateService(provider);
        MetadataCompletionPreview preview = await ScanAsync(service, Only("Actors"));
        Assert.Contains(Assert.Single(preview.Items).ProviderPlan, source => source == "JavBus");
        await ExecuteAsync("""
            UPDATE AppSettings SET ValueJson='false'
             WHERE Key IN ('metadata.javbus.enabled','metadata.metatube.enabled');
            """);

        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.ProcessPendingOnceAsync();
        MetadataCompletionItem item = Assert.Single((await service.GetAsync(preview.TaskId)).Items);

        Assert.Equal("Failed", item.Status);
        Assert.Equal("SourceUnavailable", item.FailureCategory);
        Assert.Contains("尚不能认定所有来源无可用结果", item.Reason);
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task BrokenImageSourceFallsBackToNextEnabledProviderWithoutOverwritingMovieData()
    {
        using var handler = new FallbackImageHandler();
        var provider = new FakeProviderClient(null) {
            MetadataForProvider = source => DefaultMetadata(source, "SONE-001") with {
                Images = [new MetadataImage("Poster", source == "MetaTube"
                    ? "https://source.test/blocked.png" : "https://source.test/working.png", source)]
            }
        };
        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(provider, factory: new DummyHttpClientFactory(handler)), Only("Poster"));
        MetadataCompletionItem item = Assert.Single(completed.Items, value => value.MovieId == 1);
        Assert.Equal("Completed", item.Status);
        Assert.Contains("MetaTube", provider.Calls);
        Assert.Contains("JavBus", provider.Calls);
        Assert.Contains(item.Logs, log => log.Message.Contains("MetaTube") && log.Message.Contains("HTTP 403"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Poster'"));
        Assert.Equal("Existing title", await TextAsync("SELECT Title FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task BrokenPrimaryImageUsesSameProviderDirectFallbackBeforeNextProvider()
    {
        using var handler = new FallbackImageHandler();
        var provider = new FakeProviderClient(null) {
            MetadataForProvider = source => source == "MetaTube"
                ? DefaultMetadata(source, "SONE-001") with {
                    Images = [new MetadataImage("Poster", "https://source.test/blocked.png", source)],
                    FallbackImages = [new MetadataImage("Poster", "https://source.test/working.png", source)]
                }
                : null
        };

        MetadataCompletionScanCommand options = Only("Poster") with {
            ProviderPriorities = new Dictionary<string, IReadOnlyList<string>> { ["Poster"] = ["MetaTube"] }
        };
        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(provider, factory: new DummyHttpClientFactory(handler)), options);

        MetadataCompletionItem item = Assert.Single(completed.Items, value => value.MovieId == 1);
        Assert.Equal("Completed", item.Status);
        Assert.Contains("MetaTube", provider.Calls);
        Assert.DoesNotContain("JavBus", provider.Calls);
        Assert.Contains(item.Logs, log => log.Message.Contains("MetaTube") && log.Message.Contains("HTTP 403"));
        Assert.Contains(item.Logs, log => log.Message.Contains("备用图片地址已落盘"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Poster'"));
        Assert.Equal("Existing title", await TextAsync("SELECT Title FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task FallbackOnlyImageAddressCanCompleteMissingPoster()
    {
        using var handler = new FallbackImageHandler();
        var provider = new FakeProviderClient(null) {
            MetadataForProvider = source => source == "MetaTube"
                ? DefaultMetadata(source, "SONE-001") with {
                    Images = [],
                    FallbackImages = [new MetadataImage("Poster", "https://source.test/working.png", source)]
                }
                : null
        };
        MetadataCompletionScanCommand options = Only("Poster") with {
            ProviderPriorities = new Dictionary<string, IReadOnlyList<string>> { ["Poster"] = ["MetaTube"] }
        };

        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(provider, factory: new DummyHttpClientFactory(handler)), options);

        Assert.Equal("Completed", Assert.Single(completed.Items).Status);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Poster'"));
    }

    [Fact]
    public async Task DisabledImageDownloadDoesNotBecomeAllSourcesNoResult()
    {
        await ExecuteAsync("""
            INSERT INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES
            ('metadata.metatube.downloadImages','false','boolean','2026-01-01T00:00:00Z'),
            ('metadata.javbus.downloadImages','false','boolean','2026-01-01T00:00:00Z')
            ON CONFLICT(Key) DO UPDATE SET ValueJson=excluded.ValueJson,UpdatedAt=excluded.UpdatedAt;
            """);
        var provider = new FakeProviderClient(null) {
            MetadataForProvider = source => DefaultMetadata(source, "SONE-001") with {
                Images = [new MetadataImage("Poster", "https://source.test/working.png", source)]
            }
        };

        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(provider), Only("Poster"));

        MetadataCompletionItem item = Assert.Single(completed.Items);
        Assert.Equal("Failed", item.Status);
        Assert.Equal("ImageDownloadDisabled", item.FailureCategory);
        Assert.Contains("图片下载已关闭", item.Reason);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Poster'"));
    }

    [Fact]
    public async Task JavBusCompletionKeepsSourceRefererForExternalImageHost()
    {
        using var handler = new FallbackImageHandler();
        var provider = new FakeProviderClient(null) {
            MetadataForProvider = source => source == "JavBus"
                ? DefaultMetadata(source, "SONE-001") with {
                    Images = [new MetadataImage("Poster", "https://source.test/working.png", source)]
                }
                : null
        };
        MetadataCompletionScanCommand options = Only("Poster") with {
            ProviderPriorities = new Dictionary<string, IReadOnlyList<string>> { ["Poster"] = ["JavBus"] }
        };

        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(provider, factory: new DummyHttpClientFactory(handler)), options);

        Assert.Equal("Completed", Assert.Single(completed.Items, value => value.MovieId == 1).Status);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("https://www.javbus.com/", handler.LastReferer?.ToString());
    }

    [Fact]
    public async Task FieldLevelCompletionDoesNotOverwriteExistingDescription()
    {
        ProviderMetadata metadata = DefaultMetadata("JavBus", "SONE-001", description: "Replacement", actors: ["Actor A"]);
        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(new FakeProviderClient(metadata)), Only("Actors"));

        Assert.Equal("Completed", Assert.Single(completed.Items, value => value.MovieId == 1).Status);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal("Existing description", await TextAsync("SELECT Description FROM Movies WHERE Id=1"));
    }

    [Fact]
    public async Task ExistingTargetFieldIsNotRequestedOrOverwritten()
    {
        ProviderMetadata metadata = DefaultMetadata("JavBus", "SONE-001", description: "Replacement");
        var provider = new FakeProviderClient(metadata);
        MetadataCompletionPreview preview = await ScanAsync(CreateService(provider), Only("Description"));

        Assert.DoesNotContain(preview.Items, item => item.MovieId == 1);
        Assert.Equal(0, preview.Counts.PlannedNetworkMovies);
        Assert.Empty(provider.Calls);
    }

    [Fact]
    public async Task TransientProviderFailuresUseExponentialRetry()
    {
        var delays = new DelayRecorder();
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"])) { FailuresRemaining = 2 };
        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(provider, delays.DelayAsync), Only("Actors"));

        MetadataCompletionItem item = Assert.Single(completed.Items, value => value.MovieId == 1);
        Assert.Equal("Completed", item.Status);
        Assert.Equal(3, item.Attempts);
        Assert.Contains(delays.Values, value => value >= TimeSpan.FromMilliseconds(250));
        Assert.Contains(delays.Values, value => value >= TimeSpan.FromMilliseconds(500));
    }

    [Fact]
    public async Task ProviderRateLimitSerializesSameProviderRequests()
    {
        await AddSecondStandardMovieAsync();
        var delays = new DelayRecorder();
        var firstStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseFirst = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]))
        {
            FirstCallStarted = firstStarted,
            ReleaseFirstCall = releaseFirst,
        };
        Task<MetadataCompletionPreview> execution = ExecuteAsync(CreateService(provider, delays.DelayAsync), Only("Actors") with { Concurrency = 2 });
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        releaseFirst.TrySetResult(true);
        MetadataCompletionPreview completed = await execution;

        Assert.Equal(2, completed.Counts.Completed);
        Assert.Contains(delays.Values, value => value > TimeSpan.Zero);
    }

    [Fact]
    public async Task PausedSessionCanResumeFromPersistedPlan()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"])));
        MetadataCompletionPreview preview = await ScanAsync(service, Only("Actors"));
        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);

        await service.PauseAsync(preview.TaskId);
        Assert.True((await service.GetAsync(preview.TaskId)).CanResume);
        await service.ResumeAsync(preview.TaskId);
        await service.ProcessPendingOnceAsync();

        Assert.Equal("Completed", (await service.GetAsync(preview.TaskId)).Status);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
    }

    [Fact]
    public async Task CompletionSessionRollbackRestoresDatabaseState()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"])));
        MetadataCompletionPreview completed = await ExecuteAsync(service, Only("Actors"));
        Assert.True(completed.CanRollback);

        await service.RollbackAsync(completed.TaskId);

        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM OperationAudit WHERE OperationType='MetadataCompletion' AND RevertedAt IS NOT NULL"));
        Assert.False((await service.GetAsync(completed.TaskId)).CanRollback);
    }

    [Fact]
    public async Task CompletionRefreshesMetadataHealthProjection()
    {
        await MakeMovieCompleteExceptActorsAsync();
        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]))), Only("Actors"));

        Assert.NotNull(completed.Projection.CompleteAfter);
        Assert.Equal(completed.Projection.CompleteBefore + 1, completed.Projection.CompleteAfter);
    }

    [Fact]
    public async Task RepeatedDryRunIsIdempotent()
    {
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]));
        MetadataCompletionWorkflow service = CreateService(provider);
        await ExecuteAsync(service, Only("Actors"));
        int calls = provider.Calls.Count;

        MetadataCompletionPreview second = await ScanAsync(service, Only("Actors"));

        Assert.Equal(0, second.Counts.PlannedNetworkMovies);
        Assert.Equal(calls, provider.Calls.Count);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
    }

    [Fact]
    public async Task ProviderNoDataIsClassifiedWithoutWriting()
    {
        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(new FakeProviderClient(null)), Only("Actors"));

        MetadataCompletionItem item = Assert.Single(completed.Items, value => value.MovieId == 1);
        Assert.Equal("CompletedWithErrors", completed.Status);
        Assert.Equal("NoResult", item.Status);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors"));
    }

    [Fact]
    public async Task ManualCsvImportFillsOnlyMissingActorsAndRejectsChangedFile()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        MetadataCompletionPreview completed = await ExecuteAsync(service, Only("Actors"));
        Assert.Equal("NoResult", Assert.Single(completed.Items).Status);
        long beforeScraped = await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1");
        string? beforeScrapeStatus = await TextAsync("SELECT ScrapeStatus FROM Movies WHERE Id=1");
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualTemplateAsync(completed.TaskId));
        string header = LegacyManualHeader;
        string csv = header + "\n1,SONE-001,NoResult,Actors,,2026-01-01,,Manual A|Manual B,,,,,https://example.com/poster.jpg,,\n";
        MetadataManualImportPreview rejected = await service.PreviewManualImportAsync(completed.TaskId, new(csv));
        Assert.Equal(1, rejected.Conflict);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors"));

        csv = csv.Replace("https://example.com/poster.jpg", "");
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(completed.TaskId, new(csv));
        Assert.Equal(1, preview.Ready);
        Assert.Equal(["Actors"], Assert.Single(preview.Items).Fields);
        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ExecuteManualImportAsync(
            completed.TaskId, new(csv + " ", preview.ConfirmationToken)));
        MetadataManualImportPreview applied = await service.ExecuteManualImportAsync(
            completed.TaskId, new(csv, preview.ConfirmationToken));
        Assert.Equal(1, applied.Ready);
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal("Existing title", await TextAsync("SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal("Existing description", await TextAsync("SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal("2026-01-01", await TextAsync("SELECT ReleaseDate FROM Movies WHERE Id=1"));
        Assert.Equal(beforeScraped, await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1"));
        Assert.Equal(beforeScrapeStatus, await TextAsync("SELECT ScrapeStatus FROM Movies WHERE Id=1"));
        Assert.Equal("ManualImport", await TextAsync("SELECT LegacySource FROM Actors ORDER BY Id LIMIT 1"));
        Assert.Equal(0, (await service.PreviewManualImportAsync(completed.TaskId, new(csv))).Ready);
    }

    [Fact]
    public async Task ManualCatalogLeavesCodeOnlyTitleBlankForSafeRoundtrip()
    {
        await ExecuteAsync("UPDATE Movies SET Title=Code WHERE Id=1");
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());

        Assert.Contains("SONE-001", exported);
        Assert.DoesNotContain(",\"SONE-001\",\"2026-01-01\"", exported);
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(exported));
        Assert.Equal(0, preview.Ready);
        Assert.Equal(1, preview.Skipped);
    }

    [Fact]
    public async Task FullManualCatalogExportsUnqueriedMoviesAndImportsOnlyEmptyFields()
    {
        await MakeMovieCompleteExceptActorsAsync();
        string at = Now();
        await ExecuteAsync("""
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,PlayCount,UpdatedAt) VALUES(1,1,4.5,7,$at);
            INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(1,'User tag','USER TAG',$at,$at);
            INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at);
            """, ("$at", at));
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        Assert.Contains("SONE-001", exported);
        Assert.Contains("Actors", exported);
        Assert.Contains("待来源补全", exported);
        Assert.Contains("Existing title", exported);
        Assert.Contains("2026-01-01", exported);
        Assert.Contains("Existing description", exported);
        Assert.DoesNotContain("无法补全", exported);

        string header = LegacyManualHeader;
        string csv = header + "\n" + string.Join(',', new[] {
            "1", "SONE-001", "待来源补全", "Actors", "", "", "", "Manual A|Manual B",
            "", "", "", "", "", "", ""
        }) + "\n";
        long beforeScraped = await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1");
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(csv));
        Assert.Equal(1, preview.Ready);
        Assert.Equal(["Actors"], Assert.Single(preview.Items).Fields);
        MetadataManualImportPreview applied = await service.ExecuteManualImportAsync(0,
            new(csv, preview.ConfirmationToken));
        Assert.Equal(1, applied.Ready);
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(beforeScraped, await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1"));
        Assert.Equal("Existing title", await TextAsync("SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal(1, await ScalarAsync("SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal("4.5", await TextAsync("SELECT UserRating FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(7, await ScalarAsync("SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
    }

    [Fact]
    public async Task FullManualCatalogKeepsMissingNumbersForReviewWithoutWriting()
    {
        await ExecuteAsync("UPDATE Movies SET Code='' WHERE Id=1");
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        Assert.Contains("番号待核对", exported);
        string header = LegacyManualHeader;
        string csv = header + "\n" + string.Join(',', new[] {
            "1", "", "番号待核对", "Code|Actors", "", "", "", "Manual A",
            "", "", "", "", "", "", ""
        }) + "\n";
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(csv));
        Assert.Equal(0, preview.Ready);
        Assert.Equal(1, preview.Skipped);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
    }

    [Fact]
    public async Task FullManualCatalogRequiresExplicitReviewForUncertainFileNumber()
    {
        await MakeMovieCompleteExceptActorsAsync();
        await ExecuteAsync("UPDATE MediaFiles SET FileName='unknown.mp4' WHERE MovieId=1");
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        Assert.Contains("文件名番号待核对", exported);
        string header = LegacyManualHeader;
        string[] values = ["1", "SONE-001", "文件名番号待核对", "Actors", "", "", "", "Manual A",
            "", "", "", "", "", "", ""];
        string unreviewed = header + "\n" + string.Join(',', values) + "\n";
        MetadataManualImportPreview skipped = await service.PreviewManualImportAsync(0, new(unreviewed));
        Assert.Equal(0, skipped.Ready);
        Assert.Equal(1, skipped.Skipped);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));

        values[2] = "番号已人工核对";
        string reviewed = header + "\n" + string.Join(',', values) + "\n";
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(reviewed));
        Assert.Equal(1, preview.Ready);
        MetadataManualImportPreview applied = await service.ExecuteManualImportAsync(0,
            new(reviewed, preview.ConfirmationToken));
        Assert.Equal(1, applied.Ready);
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
    }

    [Fact]
    public async Task ManualCatalogLinksPeopleAndSeriesNormalizesVerifiedNumberAndGeneratesNfo()
    {
        await ExecuteAsync("UPDATE Movies SET Code='',NfoPath='Z:\\missing\\old.nfo' WHERE Id=1");
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        string header = exported.TrimStart('\uFEFF').Split('\n')[0].TrimEnd('\r');
        Assert.Contains("ExistingFields", header);
        Assert.Contains("NfoAction", header);
        string csv = header + "\n" + string.Join(',', new[] {
            "1", "SONE-001", "番号已人工核对", "Code|Actors|Director|Series|NFO", "Title|ReleaseDate|Description",
            "Existing title", "2026-01-01", "", "Manual A|Manual B", "", "Director A", "Series A",
            "Existing description", "", "", "Generate", ""
        }) + "\n";
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(csv));
        Assert.Equal(1, preview.Ready);
        Assert.Equal(["Code", "Director", "Series", "Actors", "NFO"], Assert.Single(preview.Items).Fields);

        MetadataManualImportPreview applied = await service.ExecuteManualImportAsync(0, new(csv, preview.ConfirmationToken));
        Assert.Equal(1, applied.Ready);
        Assert.Equal("Imported", Assert.Single(applied.Items).Status);
        Assert.Equal("SONE-001", await TextAsync("SELECT Code FROM Movies WHERE Id=1"));
        Assert.Equal(2, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieDirectors WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieSeries WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM NfoDocuments WHERE MovieId=1"));
        string? nfoPath = await TextAsync("SELECT NfoPath FROM Movies WHERE Id=1");
        Assert.True(File.Exists(nfoPath));
        Assert.True(await new MediaStoragePathResolver(Database, root).IsInsideMediaStorageAsync(nfoPath!));
        Assert.Equal(0, await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1"));
        string after = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        Assert.Contains("Manual A|Manual B", after);
        Assert.Contains("Director A", after);
        Assert.Contains("Series A", after);
    }

    [Fact]
    public async Task ManualCatalogImportsReadyRowDespiteAnotherRowConflict()
    {
        await AddStandardMoviesAsync(2, 2);
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        string header = exported.TrimStart('\uFEFF').Split('\n')[0].TrimEnd('\r');
        string csv = header + "\n" + string.Join(',', new[] {
            "1", "SONE-001", "待来源补全", "Actors", "Title", "Wrong title", "", "", "Manual A", "", "", "", "", "", "", "", ""
        }) + "\n" + string.Join(',', new[] {
            "2", "SONE-002", "待来源补全", "Actors", "", "", "", "", "Manual B", "", "", "", "", "", "", "", ""
        }) + "\n";
        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(csv));
        Assert.Equal(1, preview.Ready);
        Assert.Equal(1, preview.Conflict);
        MetadataManualImportPreview result = await service.ExecuteManualImportAsync(0, new(csv, preview.ConfirmationToken));
        Assert.Equal(1, result.Ready);
        Assert.Equal(1, result.Conflict);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=2"));
    }

    [Fact]
    public async Task ManualCatalogRejectsEveryDuplicateRowAndIsolatesMalformedRows()
    {
        await AddStandardMoviesAsync(2, 2);
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        string csv = LegacyManualHeader + "\n" + string.Join(',', new[] {
            "1", "SONE-001", "待来源补全", "Actors", "", "", "", "Duplicate A", "", "", "", "", "", "", ""
        }) + "\n" + string.Join(',', new[] {
            "1", "SONE-001", "待来源补全", "Actors", "", "", "", "Duplicate B", "", "", "", "", "", "", ""
        }) + "\n" + string.Join(',', new[] {
            "invalid", "SONE-001", "待来源补全", "Actors", "", "", "", "Invalid A", "", "", "", "", "", "", ""
        }) + "\n999,SONE-999\n" + string.Join(',', new[] {
            "2", "SONE-002", "待来源补全", "Actors", "", "", "", "Valid B", "", "", "", "", "", "", ""
        }) + "\n";

        MetadataManualImportPreview preview = await service.PreviewManualImportAsync(0, new(csv));
        Assert.True(preview.Ready == 1, string.Join("; ", preview.Items.Select(item => $"{item.MovieId}:{item.Status}:{item.Reason}")));
        Assert.Equal(4, preview.Conflict);
        Assert.All(preview.Items.Take(2), item => Assert.Contains("重复 MovieId", item.Reason));
        Assert.Contains("第 4 行", preview.Items[2].Reason);
        Assert.Contains("第 5 行", preview.Items[3].Reason);

        MetadataManualImportPreview applied = await service.ExecuteManualImportAsync(0,
            new(csv, preview.ConfirmationToken));
        Assert.Equal(1, applied.Ready);
        Assert.Equal(4, applied.Conflict);
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=2"));
        string exported = System.Text.Encoding.UTF8.GetString(await service.ExportManualCatalogAsync());
        Assert.Contains("Valid B", exported);
    }

    [Fact]
    public async Task ProviderDocumentWithoutRequestedFieldsDoesNotMutateMovieStatus()
    {
        string? beforeStatus = await TextAsync("SELECT ScrapeStatus FROM Movies WHERE Id=1");
        string? beforeUpdatedAt = await TextAsync("SELECT UpdatedAt FROM Movies WHERE Id=1");
        ProviderMetadata metadata = DefaultMetadata("JavBus", "SONE-001", description: "Unrequested description");

        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(new FakeProviderClient(metadata)), Only("Actors"));

        MetadataCompletionItem item = Assert.Single(completed.Items);
        Assert.Equal("CompletedWithErrors", completed.Status);
        Assert.Equal("NoResult", item.Status);
        Assert.Empty(item.AddedFields);
        Assert.Equal(0, await ScalarAsync("SELECT IsScraped FROM Movies WHERE Id=1"));
        Assert.Equal(beforeStatus, await TextAsync("SELECT ScrapeStatus FROM Movies WHERE Id=1"));
        Assert.Equal(beforeUpdatedAt, await TextAsync("SELECT UpdatedAt FROM Movies WHERE Id=1"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM OperationAudit WHERE OperationType='MetadataCompletion'"));
    }

    [Fact]
    public async Task HistoricalCompletedSessionWithUnsuccessfulItemsIsDisplayedWithErrors()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        MetadataCompletionPreview completed = await ExecuteAsync(service, Only("Actors"));
        await ExecuteAsync("UPDATE Tasks SET Status='Completed',Stage='Completed' WHERE Id=$id", ("$id", completed.TaskId));

        MetadataCompletionPreview detail = await service.GetAsync(completed.TaskId);
        TaskDto task = Assert.Single(await ProductReader.ReadTasksAsync(Database), value => value.Id == completed.TaskId);

        Assert.Equal("CompletedWithErrors", detail.Status);
        Assert.Equal("CompletedWithErrors", detail.Stage);
        Assert.Equal("CompletedWithErrors", task.Status);
        Assert.Equal("CompletedWithErrors", task.Stage);
    }

    [Fact]
    public async Task CreatedNfoIsReportedAsPhysicalContribution()
    {
        ProviderMetadata metadata = DefaultMetadata("JavBus", "SONE-001", description: "Provider description");

        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(new FakeProviderClient(metadata)), Only("NFO"));

        MetadataCompletionItem item = Assert.Single(completed.Items);
        Assert.Equal("Completed", item.Status);
        Assert.Contains("NFO", item.AddedFields);
        string? nfoPath = await TextAsync("SELECT NfoPath FROM Movies WHERE Id=1");
        Assert.NotNull(nfoPath);
        Assert.True(File.Exists(nfoPath), nfoPath);
    }

    [Fact]
    public async Task LocalMoviesNeverEnterCompletionPlan()
    {
        string local = Path.Combine(root, "local", "local-video.mp4");
        Write(local);
        string at = Now();
        await ExecuteAsync("""
            INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
            VALUES(2,'','Local title',120,0,'local','Test',$at,$at)
            """, ("$at", at));
        await using (SqliteConnection connection = new($"Data Source={Database}")) {
            await connection.OpenAsync(); await InsertMediaAsync(connection, 2, 2, local, at);
        }

        MetadataCompletionPreview preview = await ScanAsync(CreateService(new FakeProviderClient(null)), Only("Actors"));

        Assert.DoesNotContain(preview.Items, item => item.MovieId == 2);
        Assert.Equal(1, preview.Counts.ScannedStandardMovies);
    }

    [Fact]
    public async Task P1SelectsExactlyTwentyBalancedMoviesFromEligiblePool()
    {
        await AddStandardMoviesAsync(2, 25);
        MetadataCompletionPreview preview = await ScanAsync(CreateService(new FakeProviderClient(null)),
            new MetadataCompletionScanCommand(MaxMovies: 20, SelectionSeed: 74201));

        Assert.Equal(25, preview.Counts.EligibleMovies);
        Assert.Equal(20, preview.Counts.PlannedNetworkMovies);
        Assert.Equal(20, preview.Items.Count);
        Assert.Equal(20, preview.Selection.SelectedMovieIds.Distinct().Count());
        Assert.Equal(74201, preview.Selection.Seed);
        Assert.Equal(["Actors", "Fanart", "Genres", "NFO", "Poster"],
            preview.Selection.BalancedCoverage.Keys.Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(5, preview.Selection.BalancedCoverage.Values.Distinct().Count());
    }

    [Fact]
    public async Task P1SelectionIsReproducibleAndClampsUnsafeMaximum()
    {
        await AddStandardMoviesAsync(2, 25);
        MetadataCompletionScanCommand options = new(MaxMovies: 200, SelectionSeed: 99173);
        MetadataCompletionPreview first = await ScanAsync(CreateService(new FakeProviderClient(null)), options);
        MetadataCompletionPreview second = await ScanAsync(CreateService(new FakeProviderClient(null)), options);

        Assert.Equal(20, first.Options.MaxMovies);
        Assert.Equal(first.Selection.SelectedMovieIds, second.Selection.SelectedMovieIds);
        Assert.Equal(first.Selection.BalancedCoverage, second.Selection.BalancedCoverage);
    }

    [Fact]
    public async Task P1ExecutionNeverRequestsMoreThanSelectedTwentyMovies()
    {
        await AddStandardMoviesAsync(2, 25);
        var delays = new DelayRecorder();
        var provider = new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]));
        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(provider, delays.DelayAsync),
            Only("Actors") with { MaxMovies = 20, SelectionSeed = 4567 });

        Assert.Equal(20, completed.Items.Count);
        Assert.Equal(20, completed.Counts.Completed);
        Assert.Equal(20, provider.Calls.Count);
        Assert.Equal(20, await ScalarAsync("SELECT COUNT(DISTINCT MovieId) FROM MovieActors"));
        Assert.Equal(20, completed.Counts.ActualProviderRequests["JavBus"]);
    }

    [Fact]
    public async Task ProductionAuditCapturesProviderLogsAndBeforeAfterValues()
    {
        MetadataCompletionPreview completed = await ExecuteAsync(
            CreateService(new FakeProviderClient(DefaultMetadata("JavBus", "SONE-001", actors: ["Actor A"]))),
            Only("Actors") with { SelectionSeed = 1234 });

        MetadataCompletionItem item = Assert.Single(completed.Items);
        Assert.Equal(string.Empty, item.BeforeValues["Actors"]);
        Assert.NotEqual(string.Empty, item.AfterValues["Actors"]);
        Assert.Contains(item.Logs, log => log.Provider == "JavBus" && log.Stage == "RequestStart");
        Assert.Contains(item.Logs, log => log.Provider == "JavBus" && log.Stage == "ProviderLog" && log.HttpStatusCode == 200);
        Assert.Contains(item.Logs, log => log.Provider == "JavBus" && log.Stage == "RequestSuccess");
        Assert.Contains(item.Logs, log => log.Provider == "Database" && log.Stage == "Merge");
        Assert.Equal(1, completed.Counts.ActualProviderRequests["JavBus"]);
    }

    [Fact]
    public async Task DashboardUsesLatestPersistedCompletionEvidence()
    {
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(null));
        MetadataCompletionPreview completed = await ExecuteAsync(service,
            Only("Actors") with { SelectionSeed = 81 });
        var resolver = new MediaStoragePathResolver(Database, root);
        MetadataHealthSummary health = await new MetadataHealthAnalysisService(Database, resolver).GetAsync();

        DashboardDto dashboard = await ProductReader.ReadDashboardAsync(Database, "http://127.0.0.1", health);

        Assert.Equal(1, dashboard.MetadataCompletion.EligiblePool);
        Assert.Equal(1, dashboard.MetadataCompletion.SelectedBatch);
        Assert.Equal(1, dashboard.MetadataCompletion.PendingCompletion);
        Assert.Equal(1, dashboard.MetadataCompletion.ProviderAllFailed);
        Assert.Equal(0, dashboard.MetadataCompletion.NumberAnomalies);
        Assert.Equal("NoResult", Assert.Single(completed.Items).Status);
    }

    [Fact]
    public async Task P1PreservesNonTargetMetadataAndUserState()
    {
        string at = Now();
        await ExecuteAsync("""
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,PlayCount,UpdatedAt)
            VALUES(1,1,4.5,7,$at);
            INSERT INTO Tags(Id,Name,NormalizedName,CreatedAt,UpdatedAt) VALUES(1,'User tag','USER TAG',$at,$at);
            INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at);
            """, ("$at", at));
        ProviderMetadata metadata = DefaultMetadata("JavBus", "SONE-001", "Replacement description",
            ["Unexpected actor"], ["Unexpected genre"]) with {
            Title = "Replacement title", ReleaseDate = "2030-01-01", Director = "Unexpected director",
            Studio = "Unexpected studio", Series = "Filled series", Rating = 1.0m,
        };

        MetadataCompletionPreview completed = await ExecuteAsync(CreateService(new FakeProviderClient(metadata)),
            Only("Series") with { SelectionSeed = 777 });

        Assert.Equal("Completed", Assert.Single(completed.Items).Status);
        Assert.Equal("Existing title", await TextAsync("SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal("Existing description", await TextAsync("SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal("2026-01-01", await TextAsync("SELECT ReleaseDate FROM Movies WHERE Id=1"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(0, await ScalarAsync("SELECT COUNT(*) FROM MovieGenres WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
        Assert.Equal(1, await ScalarAsync("SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(7, await ScalarAsync("SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
    }

    private MetadataCompletionWorkflow CreateService(FakeProviderClient provider,
        Func<TimeSpan, CancellationToken, Task>? delay = null, IHttpClientFactory? factory = null)
    {
        var resolver = new MediaStoragePathResolver(Database, root);
        var health = new MetadataHealthAnalysisService(Database, resolver);
        factory ??= new DummyHttpClientFactory();
        return new(Database, resolver, new MetadataProviderSettingsService(Database), provider,
            new MetadataWriteService(Database), new ImageDownloadService(factory), new NfoService(Database, resolver),
            health, new MovieNumberExtractor(FindMovieNumberRules()), new TaskLogService(Database), delay);
    }

    private static MetadataCompletionScanCommand Only(string field) => new(
        Actors: field == "Actors", Genres: field == "Genres", Poster: field == "Poster", Fanart: field == "Fanart",
        Nfo: field == "NFO", Description: field == "Description", Series: field == "Series",
        Director: field == "Director", Studio: field == "Studio", ReleaseDate: field == "ReleaseDate", Concurrency: 4);

    private async Task<MetadataCompletionPreview> ScanAsync(MetadataCompletionWorkflow service, MetadataCompletionScanCommand options)
    {
        MetadataCompletionLaunchResult launch = await service.StartDryRunAsync(options);
        await service.ProcessPendingOnceAsync();
        return await service.GetAsync(launch.TaskId);
    }

    [Fact]
    public async Task DryRunExcludesManuallyLockedMovieManualEditsFieldsFromActionablePool()
    {
        await ExecuteAsync("CREATE TABLE IF NOT EXISTS MovieManualEdits(MovieId INTEGER NOT NULL, FieldName TEXT NOT NULL, UpdatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, FieldName));");
        await ExecuteAsync("UPDATE Movies SET Description=NULL WHERE Id=1; DELETE FROM MovieActors WHERE MovieId=1;");
        await ExecuteAsync("INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Actors',$at),(1,'Description',$at)", ("$at", Now()));
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(DefaultMetadata("MetaTube", "SONE-001", "Provider Desc", ["Provider Actor"])));

        MetadataCompletionPreview preview = await ScanAsync(service, new(
            Actors: true, Genres: false, Poster: false, Fanart: false, Nfo: false,
            Description: true, Series: false, Director: false, Studio: false, ReleaseDate: false));

        Assert.Equal("NoResult", preview.Status);
        Assert.Equal(1, preview.Counts.ExcludedLocked);
        Assert.Equal(0, preview.Counts.PlannedNetworkMovies);
    }

    [Fact]
    public async Task ExecutionRespectsMovieManualEditsAddedAfterDryRun()
    {
        await ExecuteAsync("CREATE TABLE IF NOT EXISTS MovieManualEdits(MovieId INTEGER NOT NULL, FieldName TEXT NOT NULL, UpdatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, FieldName));");
        await ExecuteAsync("UPDATE Movies SET Description=NULL WHERE Id=1;");
        MetadataCompletionWorkflow service = CreateService(new FakeProviderClient(DefaultMetadata("MetaTube", "SONE-001", "Provider Desc")));

        MetadataCompletionPreview preview = await ScanAsync(service, Only("Description"));
        Assert.Equal("PreviewReady", preview.Status);

        // User manually edits & locks Description AFTER DryRun but BEFORE Execute
        await ExecuteAsync("UPDATE Movies SET Description='User Final Desc' WHERE Id=1;");
        await ExecuteAsync("INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Description',$at)", ("$at", Now()));

        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.ProcessPendingOnceAsync();
        MetadataCompletionPreview result = await service.GetAsync(preview.TaskId);

        Assert.Equal("User Final Desc", await TextAsync("SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal("Skipped", Assert.Single(result.Items).Status);
    }

    private async Task<MetadataCompletionPreview> ExecuteAsync(MetadataCompletionWorkflow service, MetadataCompletionScanCommand options)
    {
        MetadataCompletionPreview preview = await ScanAsync(service, options);
        await service.ExecuteConfirmedAsync(preview.TaskId, preview.ConfirmationToken);
        await service.ProcessPendingOnceAsync();
        return await service.GetAsync(preview.TaskId);
    }

    private async Task AddSecondStandardMovieAsync()
    {
        string second = Path.Combine(root, "media", "SONE-002.mp4"); Write(second); string at = Now();
        await ExecuteAsync("""
            INSERT INTO Movies(Id,Code,Title,Description,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
            VALUES(2,'SONE-002','Second','Description','2026-01-02',3600,0,'pending','Test',$at,$at)
            """, ("$at", at));
        await using SqliteConnection connection = new($"Data Source={Database}"); await connection.OpenAsync();
        await InsertMediaAsync(connection, 2, 1, second, at);
    }

    private async Task AddStandardMoviesAsync(int firstId, int lastId)
    {
        string at = Now();
        await using SqliteConnection connection = new($"Data Source={Database}");
        await connection.OpenAsync();
        for (int id = firstId; id <= lastId; id++) {
            string code = $"SONE-{id:000}";
            string path = Path.Combine(root, "media", code + ".mp4");
            Write(path);
            await ExecuteAsync(connection, """
                INSERT INTO Movies(Id,Code,Title,Description,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES($id,$code,$title,'Description','2026-01-02',3600,0,'pending','Test',$at,$at)
                """, ("$id", id), ("$code", code), ("$title", $"Movie {id}"), ("$at", at));
            await InsertMediaAsync(connection, id, 1, path, at);
        }
    }

    private async Task MakeMovieCompleteExceptActorsAsync()
    {
        string poster = Path.Combine(Storage, "Covers", "SONE-001.jpg");
        string fanart = Path.Combine(Storage, "Fanart", "SONE-001.jpg");
        string nfo = Path.Combine(Storage, "NFO", "SONE-001", "SONE-001.nfo");
        Write(poster); Write(fanart); Write(nfo); string at = Now();
        await ExecuteAsync("""
            INSERT INTO Genres(Id,Name,NormalizedName) VALUES(1,'Genre','GENRE');
            INSERT INTO MovieGenres(MovieId,GenreId) VALUES(1,1);
            INSERT INTO Studios(Id,Name,NormalizedName) VALUES(1,'Studio','STUDIO');
            INSERT INTO MovieStudios(MovieId,StudioId,RelationType) VALUES(1,1,'Studio');
            INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,CreatedAt,UpdatedAt,Ownership,ValidationStatus)
            VALUES(1,'Poster',$poster,1,$at,$at,'Provider','Valid'),(1,'Fanart',$fanart,1,$at,$at,'Provider','Valid');
            UPDATE Movies SET NfoPath=$nfo WHERE Id=1;
            INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,EncodingName,CreatedAt,UpdatedAt)
            VALUES(1,$nfo,'LMM',0,'utf-8',$at,$at);
            """, ("$poster", poster), ("$fanart", fanart), ("$nfo", nfo), ("$at", at));
    }

    private static ProviderMetadata DefaultMetadata(string provider, string code, string? description = null,
        IReadOnlyList<string>? actors = null, IReadOnlyList<string>? genres = null) =>
        new(provider, code, code, null, description, null, null, null, null, null, null, null,
            genres ?? [], actors ?? [], []);

    private static async Task InsertMediaAsync(SqliteConnection connection, long movieId, long libraryId, string path, string at)
    {
        await ExecuteAsync(connection, """
            INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt)
            VALUES($movie,$library,$path,$normalized,$name,'.mp4',3,'Video','Test',1,'Present',3600,$at,$at)
            """, ("$movie", movieId), ("$library", libraryId), ("$path", path),
            ("$normalized", path.ToUpperInvariant()), ("$name", Path.GetFileName(path)), ("$at", at));
    }

    private async Task ExecuteAsync(string sql, params (string, object?)[] parameters)
    {
        await using SqliteConnection connection = new($"Data Source={Database}"); await connection.OpenAsync();
        await ExecuteAsync(connection, sql, parameters);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql, params (string, object?)[] parameters)
    {
        await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql;
        foreach ((string name, object? value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> ScalarAsync(string sql)
    {
        await using SqliteConnection connection = new($"Data Source={Database}"); await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync() ?? 0L);
    }

    private async Task<string?> TextAsync(string sql)
    {
        await using SqliteConnection connection = new($"Data Source={Database}"); await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql;
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static void Write(string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllBytes(path, [1, 2, 3]); }
    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent) {
            string path = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("movie-number-rules.json");
    }
    private static string Now() => DateTimeOffset.UtcNow.ToString("O");

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }

    private sealed class FakeProviderClient(ProviderMetadata? metadata) : IMetadataCompletionProviderClient
    {
        private int failuresRemaining;
        private int callCount;
        public ConcurrentQueue<string> Calls { get; } = new();
        public Func<string, ProviderMetadata?>? MetadataForProvider { get; init; }
        public Func<string, Exception?>? ErrorForProvider { get; init; }
        public int FailuresRemaining { get => failuresRemaining; set => failuresRemaining = value; }
        public TaskCompletionSource<bool>? FirstCallStarted { get; init; }
        public TaskCompletionSource<bool>? ReleaseFirstCall { get; init; }

        public async Task<ProviderMetadata?> GetMetadataAsync(string provider, string code, string moviePath,
            MetadataProviderContext context, CancellationToken cancellationToken)
        {
            Calls.Enqueue(provider);
            if (Interlocked.Increment(ref callCount) == 1 && FirstCallStarted is not null)
            {
                FirstCallStarted.TrySetResult(true);
                if (ReleaseFirstCall is not null) await ReleaseFirstCall.Task.WaitAsync(cancellationToken);
            }
            if (Interlocked.Decrement(ref failuresRemaining) >= 0) throw new HttpRequestException("transient network failure");
            if (ErrorForProvider?.Invoke(provider) is { } error) throw error;
            await (context.ProviderLog?.Invoke(provider, "Detail HTTP 200", cancellationToken) ?? Task.CompletedTask);
            ProviderMetadata? selected = MetadataForProvider is null ? metadata : MetadataForProvider(provider);
            ProviderMetadata? result = selected is null ? null : selected with { Provider = provider, ExternalId = code, Code = code };
            return result;
        }
    }

    private sealed class DelayRecorder
    {
        public ConcurrentBag<TimeSpan> Values { get; } = [];
        public Task DelayAsync(TimeSpan value, CancellationToken cancellationToken) { Values.Add(value); return Task.CompletedTask; }
    }

    private sealed class DummyHttpClientFactory(HttpMessageHandler? handler = null) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => handler is null ? new() : new HttpClient(handler, disposeHandler: false);
    }

    private sealed class FallbackImageHandler : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        public Uri? LastReferer { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            LastReferer = request.Headers.Referrer;
            if (request.RequestUri?.AbsolutePath == "/blocked.png")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden));
            using var bitmap = new SKBitmap(32, 32);
            using var canvas = new SKCanvas(bitmap);
            canvas.Clear(SKColors.CornflowerBlue);
            using SKImage image = SKImage.FromBitmap(bitmap);
            using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
            var response = new HttpResponseMessage(HttpStatusCode.OK) {
                Content = new ByteArrayContent(png.ToArray())
            };
            response.Content.Headers.ContentType = new("image/png");
            return Task.FromResult(response);
        }
    }
}

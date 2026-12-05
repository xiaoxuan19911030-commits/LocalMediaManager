using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class SmartTaggingAndRecommendationsTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-smart-292-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private static IMovieNumberExtractor Extractor => new MovieNumberExtractor(FindRulesPath());

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task BatchNumberRepairCommitsWithOperationAuditAndRespectsManualCodeLock()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'WRONG-001','WRONG-001',0,0,'pending','Test',$at,$at,$at),
                       (2,'WRONG-002','WRONG-002',0,0,'pending','Test',$at,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES (1,1,'/m/SONE-104-C.mp4','/m/sone-104-c.mp4','SONE-104-C.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (2,1,'/m/ABP-777.mp4','/m/abp-777.mp4','ABP-777.mp4',10,'Video','Local',1,'Present',$at,$at)
                """, ("$at", at));
        }

        var numberService = new MovieNumberManagementService(Database, Extractor);
        // User manually locks movie 2's code.
        await numberService.ReidentifyAsync(2, "CUSTOM-222");

        BatchNumberRepairPreviewResult preview = await numberService.PreviewBatchRepairAsync(new BatchNumberRepairPreviewCommand());
        Assert.Equal(1, preview.SafeUpdateCount);
        BatchNumberRepairCandidate only = Assert.Single(preview.Candidates);
        Assert.Equal(1L, only.MovieId);
        Assert.Equal("SONE-104", only.ProposedCode);

        BatchNumberRepairExecuteResult executed = await numberService.ExecuteBatchRepairAsync(new BatchNumberRepairExecuteCommand(preview.ConfirmationToken, null, ApplySuffixTags: true));
        Assert.Equal(1, executed.UpdatedMovies);
        Assert.True(executed.SuffixTagsAdded >= 1);

        await using var verify = await OpenWriteAsync();
        Assert.Equal("SONE-104", await ScalarTextAsync(verify, "SELECT Code FROM Movies WHERE Id=1"));
        Assert.Equal("CUSTOM-222", await ScalarTextAsync(verify, "SELECT Code FROM Movies WHERE Id=2"));
        Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='BatchNumberRepair' AND EntityType='Movies' AND EntityId=0"));
        Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='字幕'"));
    }

    [Fact]
    public async Task SmartAutoTaggingSeparatesNativeUncensoredAndCrackedMatchesObjectiveGenresAndHonorsExclusions()
    {
        string subDir = Path.Combine(root, "sub-test");
        Directory.CreateDirectory(subDir);
        string subVideo = Path.Combine(subDir, "SUB-901.mp4");
        await File.WriteAllBytesAsync(subVideo, [1, 2]);
        await File.WriteAllTextAsync(Path.Combine(subDir, "SUB-901.chs.srt"), "1\n00:00:01,000 --> 00:00:02,000\nhello");

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'ABP-101','原片无码流出',0,1,'complete','Test',$at,$at,$at),
                       (2,'ABP-102','去码破解',0,1,'complete','Test',$at,$at,$at),
                       (3,'ABP-103','普通有码',0,1,'complete','Test',$at,$at,$at),
                       (4,'SUB-901','外挂字幕片',0,1,'complete','Test',$at,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES (1,1,'/m/ABP-101-原片无码流出.mp4','/m/abp-101.mp4','ABP-101-原片无码流出.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (2,1,'/m/ABP-102-无码破解.mp4','/m/abp-102.mp4','ABP-102-无码破解.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (3,1,'/m/ABP-103.mp4','/m/abp-103.mp4','ABP-103.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (4,1,$subVideo,$subNorm,'SUB-901.mp4',10,'Video','Local',1,'Present',$at,$at)
                """, ("$at", at), ("$subVideo", subVideo), ("$subNorm", subVideo.ToLowerInvariant()));
            // Seed existing custom user tag "白虎" and rating genre trap "五星".
            await ExecuteAsync(db, """
                INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt)
                VALUES (500,'白虎','白虎','User',(SELECT Id FROM TagCategories WHERE Name='身材 / 特征'),$at,$at);
                INSERT INTO Genres(Id,Name,NormalizedName) VALUES (10,'パイパン','パイパン'),(11,'五星','五星');
                INSERT INTO MovieGenres(MovieId,GenreId) VALUES (3,10),(3,11);
                """, ("$at", at));
        }

        FilenameSuffixBackfillResult first = await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);
        Assert.True(first.TagsAdded >= 4);

        await using (var verify = await OpenWriteAsync()) {
            // Movie 1: native uncensored -> 无码 only (no AI-破解, no 有码)
            Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='无码'"));
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='AI-破解'"));
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='有码'"));

            // Movie 2: cracked -> AI-破解 only (never mislabeled 无码 or 有码)
            Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=2 AND t.Name='AI-破解'"));
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=2 AND t.Name='无码'"));

            // Movie 3: standard scraped -> 有码 only; objective genre 白虎 & rating genre 五星 are NEVER auto-tagged.
            Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=3 AND t.Name='有码'"));
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=3 AND t.Name='白虎'"));
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=3 AND t.Name='五星'"));

            // Movie 4: sidecar .srt -> 字幕
            Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=4 AND t.Name='字幕'"));
        }

        long censoredTagId;
        await using (var readId = await OpenWriteAsync()) {
            censoredTagId = await ScalarLongAsync(readId, "SELECT Id FROM Tags WHERE Name='有码' AND Source='User' LIMIT 1");
        }

        // User manually removes 有码 from Movie 3 -> exclusion recorded; backfill must NOT re-add it.
        var writer = new ProductWriter(Database);
        await writer.UpdateMovieTagsAsync(3, new MovieTagsCommand(RemoveTagIds: [censoredTagId]));
        await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);

        await using (var verifyExcl = await OpenWriteAsync()) {
            Assert.Equal(0, await ScalarLongAsync(verifyExcl, $"SELECT COUNT(*) FROM MovieTags WHERE MovieId=3 AND TagId={censoredTagId}"));
            Assert.Equal(1, await ScalarLongAsync(verifyExcl, $"SELECT COUNT(*) FROM MovieTagExclusions WHERE MovieId=3 AND TagId={censoredTagId}"));
        }
    }

    [Fact]
    public async Task MultiEditionPrimaryPriorityAutoPromotesUntilManualLockAndPreservesMultiPartOrder()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt) VALUES(1,'ABP-555','ABP-555',0,1,'complete','Test',$at,$at,$at),(2,'PART-888','PART-888',0,1,'complete','Test',$at,$at,$at)", ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,PartIndex,ExistsState,CreatedAt,UpdatedAt)
                VALUES (10,1,1,'/m/ABP-555.mp4','/m/abp-555.mp4','ABP-555.mp4',10,'Video','Local',1,NULL,'Present',$at,$at),
                       (11,1,1,'/m/ABP-555-AI破解.mp4','/m/abp-555-cracked.mp4','ABP-555-AI破解.mp4',10,'Video','Local',0,NULL,'Present',$at,$at),
                       (12,1,1,'/m/ABP-555-原片无码流出-C.mp4','/m/abp-555-uc.mp4','ABP-555-原片无码流出-C.mp4',10,'Video','Local',0,NULL,'Present',$at,$at),
                       (20,2,1,'/m/PART-888-cd1.mp4','/m/part-888-cd1.mp4','PART-888-cd1.mp4',10,'Video','Local',1,1,'Present',$at,$at),
                       (21,2,1,'/m/PART-888-cd2-C.mp4','/m/part-888-cd2-c.mp4','PART-888-cd2-C.mp4',10,'Video','Local',0,2,'Present',$at,$at)
                """, ("$at", at));
        }

        await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);

        await using (var verify = await OpenWriteAsync()) {
            // Earliest registered valid file (10) remains primary; backfill only populates Edition labels.
            Assert.Equal(10, await ScalarLongAsync(verify, "SELECT Id FROM MediaFiles WHERE MovieId=1 AND IsPrimary=1"));
            Assert.Equal("无码 · 字幕", await ScalarTextAsync(verify, "SELECT Edition FROM MediaFiles WHERE Id=12"));
            Assert.Equal("AI-破解", await ScalarTextAsync(verify, "SELECT Edition FROM MediaFiles WHERE Id=11"));
            Assert.Equal("有码", await ScalarTextAsync(verify, "SELECT Edition FROM MediaFiles WHERE Id=10"));
            // Movie 1 must NOT get 有码 tag when 无码/AI-破解 exist.
            Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='有码'"));
            // Movie 2 keeps Part 1 (20) as primary even though Part 2 (21) has a -C subtitle suffix.
            Assert.Equal(20, await ScalarLongAsync(verify, "SELECT Id FROM MediaFiles WHERE MovieId=2 AND IsPrimary=1"));
        }

        // User manually picks 11 (AI-破解) as primary -> locked against automation overrides!
        await new ProductWriter(Database).SetPrimaryMediaFileAsync(1, 11);
        await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);

        await using var verifyLock = await OpenWriteAsync();
        Assert.Equal(11, await ScalarLongAsync(verifyLock, "SELECT Id FROM MediaFiles WHERE MovieId=1 AND IsPrimary=1"));
        Assert.Equal(1, await ScalarLongAsync(verifyLock, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName='PrimaryMediaFile'"));
    }

    [Fact]
    public async Task AutomationPlansIncludeThreeNewBuiltInsAndScreenshotBackfillCoversAllLibraryTypes()
    {
        var store = new AutomationPlanStore(Database);
        await store.EnsureBuiltInPlansAsync();
        IReadOnlyList<AutomationPlan> plans = await store.ReadPlansAsync();
        AutomationPlan smartTagPlan = Assert.Single(plans, p => p.PlanKey == AutomationSchedulerCore.SmartAutoTagPlanKey);
        Assert.False(smartTagPlan.IsEnabled);
        Assert.All(smartTagPlan.Schedules, s => Assert.False(s.IsEnabled));
        Assert.Contains(plans, p => p.PlanKey == AutomationSchedulerCore.OrphanResourceScanPlanKey && p.IsEnabled);
        Assert.Contains(plans, p => p.PlanKey == AutomationSchedulerCore.MissingScreenshotBackfillPlanKey && p.IsEnabled);

        string existingShot = Path.Combine(root, "images", "s3.png");
        Directory.CreateDirectory(Path.GetDirectoryName(existingShot)!);
        await File.WriteAllBytesAsync(existingShot, [1, 2, 3, 4]);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,'Online',$at,$at),(2,'Local','Local',0,1,1,'Online',$at,$at),(3,'Fold','Local',1,1,2,'Online',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt) VALUES(1,'STD-1','Std No Shot',0,1,'complete','Test',$at,$at,$at),(2,'','Local No Shot',0,0,'pending','Test',$at,$at,$at),(3,'STD-3','Std Has Shot',0,1,'complete','Test',$at,$at,$at),(4,'','Folder No Shot',0,0,'pending','Test',$at,$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,'/s/1.mp4','/s/1.mp4','1.mp4',10,'Video','Local',1,'Present',$at,$at),(2,2,'/l/2.mp4','/l/2.mp4','2.mp4',10,'Video','Local',1,'Present',$at,$at),(3,1,'/s/3.mp4','/s/3.mp4','3.mp4',10,'Video','Local',1,'Present',$at,$at),(4,3,'/f/4.mp4','/f/4.mp4','4.mp4',10,'Video','Local',1,'Present',$at,$at)", ("$at", at));
            await ExecuteAsync(db, "INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,CreatedAt,UpdatedAt) VALUES(3,'Screenshot',$shot,1,$at,$at)", ("$shot", existingShot), ("$at", at));
        }

        var pathResolver = new MediaStoragePathResolver(Database, root);
        var imageWorkflow = new ImageWorkflowService(Database, Path.Combine(root, "images"), pathResolver);
        await using var logs = new TaskLogService(Database);
        var gen = new ImageGenerationTaskService(Database, pathResolver, imageWorkflow, logs, new FfmpegLocator(Database, root));
        IReadOnlyList<long> created = await gen.EnqueueMissingScreenshotsBatchAsync(batchLimit: 10);

        Assert.Equal(3, created.Count);
        await using var verify = await OpenWriteAsync();
        Assert.Equal(3, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND Status='Pending'"));
        Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND CurrentMovieId=3"));
    }

    [Fact]
    public async Task MissingScreenshotBackfillPrioritizesNeverFailedCoolsDownFailuresExceedsTwentyAndVerifiesDiskFiles()
    {
        string imagesRoot = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(imagesRoot);
        string realShot = Path.Combine(imagesRoot, "REAL-1", "REAL-1-screenshot-01.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(realShot)!);
        await File.WriteAllBytesAsync(realShot, [1, 2, 3, 4]);
        string hollowShot = Path.Combine(imagesRoot, "HOLLOW-1", "HOLLOW-1-screenshot-01.jpg"); // Does NOT exist on disk

        DateTimeOffset now = DateTimeOffset.UtcNow;
        string olderAt = now.AddDays(-1).ToString("O");
        string newerAt = now.ToString("O");
        string recentFailAt = now.AddHours(-2).ToString("O");
        string expiredFailAt = now.AddDays(-10).ToString("O");

        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,'Online',$at,$at)", ("$at", olderAt));
            // 1: never attempted & hollow DB image -> MUST be picked before newer recent failure!
            // 2: valid physical screenshot on disk -> MUST be skipped!
            // 3: newer ImportedAt, failed 2h ago (inside 7-day cooldown) -> MUST be skipped!
            // 4: failed 10d ago (cooldown expired) -> picked only after never-failed movies!
            // 5..34: 30 more never-failed movies -> tests default batch > 20!
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'HOLLOW-1','Hollow',0,1,'complete','Test',$older,$older,$older),
                       (2,'REAL-1','Real',0,1,'complete','Test',$newer,$newer,$newer),
                       (3,'FAIL-RECENT','RecentFail',0,1,'complete','Test',$newer,$newer,$newer),
                       (4,'FAIL-OLD','OldFail',0,1,'complete','Test',$older,$older,$older)
                """, ("$older", olderAt), ("$newer", newerAt));
            for (int id = 5; id <= 34; id++) {
                await ExecuteAsync(db, """
                    INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                    VALUES ($id,$code,$code,0,1,'complete','Test',$older,$older,$older)
                    """, ("$id", id), ("$code", $"BULK-{id:000}"), ("$older", olderAt));
            }
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                SELECT Id,1,'/s/'||Id||'.mp4','/s/'||Id||'.mp4',Id||'.mp4',10,'Video','Local',1,'Present',$older,$older FROM Movies
                """, ("$older", olderAt));
            await ExecuteAsync(db, """
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,CreatedAt,UpdatedAt)
                VALUES (1,'Screenshot',$hollow,1,$older,$older),
                       (2,'Screenshot',$real,1,$older,$older)
                """, ("$hollow", hollowShot), ("$real", realShot), ("$older", olderAt));
            await ExecuteAsync(db, """
                INSERT INTO Tasks(TaskType,Status,Stage,Progress,TotalItems,CompletedItems,PayloadJson,CreatedAt,UpdatedAt,CompletedAt,CurrentMovieId)
                VALUES ('Screenshot','Failed','Failed',0,1,0,'{}',$recent,$recent,$recent,3),
                       ('Screenshot','Failed','Failed',0,1,0,'{}',$expired,$expired,$expired,4)
                """, ("$recent", recentFailAt), ("$expired", expiredFailAt));
        }

        var pathResolver = new MediaStoragePathResolver(Database, root, imagesRoot);
        var imageWorkflow = new ImageWorkflowService(Database, imagesRoot, pathResolver);
        await using var logs = new TaskLogService(Database);
        var gen = new ImageGenerationTaskService(Database, pathResolver, imageWorkflow, logs, new FfmpegLocator(Database, root));

        Assert.False(await gen.HasGeneratedScreenshotsAsync(1, CancellationToken.None));
        Assert.True(await gen.HasGeneratedScreenshotsAsync(2, CancellationToken.None));

        IReadOnlyList<long> created = await gen.EnqueueMissingScreenshotsBatchAsync(cancellationToken: CancellationToken.None);
        Assert.Equal(32, created.Count); // 1 (hollow) + 5..34 (30 bulk) + 4 (expired fail) = 32 > 20!

        await using var verify = await OpenWriteAsync();
        Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND Status='Pending' AND CurrentMovieId=1"));
        Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND Status='Pending' AND CurrentMovieId=2"));
        Assert.Equal(0, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND Status='Pending' AND CurrentMovieId=3"));
        Assert.Equal(1, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='Screenshot' AND Status='Pending' AND CurrentMovieId=4"));
        long firstPendingMovie = await ScalarLongAsync(verify, $"SELECT CurrentMovieId FROM Tasks WHERE Id={created[0]}");
        long lastPendingMovie = await ScalarLongAsync(verify, $"SELECT CurrentMovieId FROM Tasks WHERE Id={created[^1]}");
        Assert.NotEqual(4, firstPendingMovie); // never-failed always before expired failures
        Assert.Equal(4, lastPendingMovie);
    }

    [Fact]
    public async Task PersonalRecommendationsFollowPositiveLadderDiversifyActorsSupportSwapAndDismiss()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at)", ("$at", at));
            // Seed movies: 1 (5★ Actor A), 2 (1★ Actor B - low positive, NOT negative), candidates 10,11,12 (Actor A), 13 (Actor B)
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'SEED-5','5星片',1800,1,'complete','Test',$at,$at,$at),
                       (2,'SEED-1','1星片',1800,1,'complete','Test',$at,$at,$at),
                       (10,'CAND-A1','候选A1',0,1,'complete','Test',$at,$at,$at),
                       (11,'CAND-A2','候选A2',0,1,'complete','Test',$at,$at,$at),
                       (12,'CAND-A3','候选A3',0,1,'complete','Test',$at,$at,$at),
                       (13,'CAND-B1','候选B1',0,1,'complete','Test',$at,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                SELECT Id,1,'/m/'||Code||'.mp4','/m/'||lower(Code)||'.mp4',Code||'.mp4',10,'Video','Local',1,'Present',$at,$at FROM Movies;
                INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'ActorA','actora','Test',$at,$at),(2,'ActorB','actorb','Test',$at,$at);
                INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,1,'',0),(10,1,'',0),(11,1,'',0),(12,1,'',0),(2,2,'',0),(13,2,'',0);
                INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,LastPositionSeconds,UpdatedAt)
                VALUES (1,1,5,1,0,0,$at),(2,1,1,1,0,0,$at);
                """, ("$at", at));
        }

        // Request limit 3: ActorA is higher weighted than ActorB, diversity caps ActorA at 2 so 13 (ActorB) gets promoted into slot 3!
        IReadOnlyList<PersonalRecommendationDto> recs = await ProductReader.ReadPersonalRecommendationsAsync(Database, "http://localhost", limit: 3);
        Assert.Equal(3, recs.Count);
        Assert.True(recs[0].Score > recs[^1].Score);
        Assert.Contains(recs, r => r.Item.DataId == 13); // Positive 1★ still recommends B1, and actor diversity gave B1 slot 3!

        // Exclude 10, 11 ("换一批") -> returns 12, 13
        IReadOnlyList<PersonalRecommendationDto> swapped = await ProductReader.ReadPersonalRecommendationsAsync(Database, "http://localhost", limit: 3, excludeMovieIds: [10, 11]);
        Assert.DoesNotContain(swapped, r => r.Item.DataId is 10 or 11);
        Assert.Contains(swapped, r => r.Item.DataId == 12);

        // Dismiss movie 10 -> permanently excluded
        await new ProductWriter(Database).DismissRecommendationAsync(10);
        IReadOnlyList<PersonalRecommendationDto> afterDismiss = await ProductReader.ReadPersonalRecommendationsAsync(Database, "http://localhost", limit: 12);
        Assert.DoesNotContain(afterDismiss, r => r.Item.DataId == 10);
    }

    private async Task<SqliteConnection> OpenWriteAsync()
    {
        var c = new SqliteConnection($"Data Source={Database};Pooling=False");
        await c.OpenAsync();
        return c;
    }

    [Fact]
    public async Task FilenameSuffixBackfillHandlesMultiFileMovieWithoutPrimaryWithoutNre()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, "INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'Std','Standard',0,1,0,$at,$at)", ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'SNOS-359','SNOS-359',0,0,'pending','Test',$at,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES (1,1,'/m/SNOS-359.mp4','/m/snos-359.mp4','SNOS-359.mp4',10,'Video','Local',0,'Present',$at,$at),
                       (1,1,'/m/SNOS-359-C.mp4','/m/snos-359-c.mp4','SNOS-359-C.mp4',12,'Video','Local',0,'Present',$at,$at),
                       (1,1,'/m/SNOS-359-UC.mp4','/m/snos-359-uc.mp4','SNOS-359-UC.mp4',15,'Video','Local',0,'Missing',$at,$at)
                """, ("$at", at));
        }

        FilenameSuffixBackfillResult result = await FilenameSuffixTagService.BackfillAllMoviesAsync(Database);
        Assert.True(result.CheckedMovies >= 1);
        await using var verify = await OpenWriteAsync();
        Assert.Equal(1L, await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MediaFiles WHERE MovieId=1 AND IsPrimary=1"));
        Assert.True(await ScalarLongAsync(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1") >= 1);
    }

    [Fact]
    public void SuffixDetectionRejectsCodecAndBrandSingleLetterFalsePositivesWhileKeepingRealTokens()
    {
        Assert.Empty(FilenameSuffixTagService.DetectTags("SSIS-123-ch264.mp4"));
        Assert.Empty(FilenameSuffixTagService.DetectTags("SSIS-123 Studio C.mp4"));
        Assert.Empty(FilenameSuffixTagService.DetectTags("SSIS-123 Cカップ.mp4"));
        Assert.Empty(FilenameSuffixTagService.DetectTags("SSIS-123 U-NEXT.mp4"));

        Assert.Contains(FilenameSuffixTagService.DetectTags("SSIS-123-C.mp4"), t => t.Tag == "字幕");
        Assert.Contains(FilenameSuffixTagService.DetectTags("SSIS-123 [C].mp4"), t => t.Tag == "字幕");
        var uncensoredSub = FilenameSuffixTagService.DetectTags("SSIS-123-U-CH.mp4");
        Assert.Contains(uncensoredSub, t => t.Tag == "无码");
        Assert.Contains(uncensoredSub, t => t.Tag == "字幕");
    }

    [Fact]
    public async Task BatchNumberRepairCollisionScopeMatchesBetweenPreviewAndExecute()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenWriteAsync()) {
            await ExecuteAsync(db, """
                INSERT INTO Libraries(Id,Name,LibraryType,IsFolder,IsEnabled,AvailabilityStatus,SortOrder,CreatedAt,UpdatedAt)
                VALUES (1,'OnlineStd','Standard',0,1,'Online',0,$at,$at),
                       (2,'DisabledStd','Standard',0,0,'Online',1,$at,$at),
                       (3,'OfflineStd','Standard',0,1,'Offline',2,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
                VALUES (1,'WRONG-001','Target',0,0,'pending','Test',$at,$at,$at),
                       (2,'SONE-104','DisabledDup',0,0,'pending','Test',$at,$at,$at),
                       (3,'SONE-104','OfflineDup',0,0,'pending','Test',$at,$at,$at),
                       (4,'SONE-104','MissingDup',0,0,'pending','Test',$at,$at,$at)
                """, ("$at", at));
            await ExecuteAsync(db, """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES (1,1,'/m/SONE-104.mp4','/m/sone-104.mp4','SONE-104.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (2,2,'/d/SONE-104.mp4','/d/sone-104.mp4','SONE-104.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (3,3,'/o/SONE-104.mp4','/o/sone-104.mp4','SONE-104.mp4',10,'Video','Local',1,'Present',$at,$at),
                       (4,1,'/x/SONE-104.mp4','/x/sone-104.mp4','SONE-104.mp4',10,'Video','Local',1,'Missing',$at,$at)
                """, ("$at", at));
        }

        var service = new MovieNumberManagementService(Database, Extractor);
        BatchNumberRepairPreviewResult preview = await service.PreviewBatchRepairAsync(new BatchNumberRepairPreviewCommand(LibraryId: 1));
        Assert.Equal(1, preview.SafeUpdateCount);
        Assert.Equal(0, preview.ConflictCount);

        BatchNumberRepairExecuteResult executed = await service.ExecuteBatchRepairAsync(new BatchNumberRepairExecuteCommand(preview.ConfirmationToken));
        Assert.Equal(1, executed.UpdatedMovies);
    }

    private static string FindRulesPath()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null) {
            string candidate = Path.Combine(dir, "movie-number-rules.json");
            if (File.Exists(candidate)) return candidate;
            candidate = Path.Combine(dir, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(candidate)) return candidate;
            dir = Path.GetDirectoryName(dir);
        }
        throw new FileNotFoundException("movie-number-rules.json not found");
    }

    private static async Task ExecuteAsync(SqliteConnection db, string sql, params (string, object)[] parameters)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in parameters) cmd.Parameters.AddWithValue(k, v);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarLongAsync(SqliteConnection db, string sql)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<string?> ScalarTextAsync(SqliteConnection db, string sql)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }
}

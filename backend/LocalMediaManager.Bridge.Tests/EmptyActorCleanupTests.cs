using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class EmptyActorCleanupTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-empty-actor-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private ActorCatalogService catalog = null!;
    private ProductWriter writer = null!;
    private LibraryWorkflowService libraryWorkflow = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        catalog = new ActorCatalogService(Database);
        writer = new ProductWriter(Database);
        libraryWorkflow = new LibraryWorkflowService(Database);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task DeleteMovie_CleansNewlyOrphanedScraperActorsPreservingSharedCustomUserEditedAndOfflineLinked()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        string avatarPath = Path.Combine(root, "avatars", "solo.jpg");
        string cachePath = Path.Combine(root, "cache", "solo_thumb.webp");
        Directory.CreateDirectory(Path.GetDirectoryName(avatarPath)!);
        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        await File.WriteAllBytesAsync(avatarPath, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(cachePath, [5, 6, 7]);
        string media1 = Path.Combine(root, "m1.mp4");
        string media2 = Path.Combine(root, "m2.mp4");
        string media3 = Path.Combine(root, "m3.mp4");
        await File.WriteAllBytesAsync(media1, [1]);
        await File.WriteAllBytesAsync(media2, [2]);
        await File.WriteAllBytesAsync(media3, [3]);

        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'OnlineLib',1,'Online',$at,$at),(2,'OfflineLib',0,'Offline',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt) VALUES(1,'ABC-001','Movie 1',600,1,'Scraped',$at,$at),(2,'ABC-002','Movie 2',600,1,'Scraped',$at,$at),(3,'ABC-003','Offline Movie',600,1,'Scraped',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,1,$p1,$n1,'m1.mp4','.mp4',1,'Video','Local',1,'Present',$at,$at),(2,2,1,$p2,$n2,'m2.mp4','.mp4',1,'Video','Local',1,'Present',$at,$at),(3,3,2,$p3,$n3,'m3.mp4','.mp4',1,'Video','Local',1,'Offline',$at,$at)",
                ("$p1", media1), ("$n1", media1.ToLowerInvariant()), ("$p2", media2), ("$n2", media2.ToLowerInvariant()), ("$p3", media3), ("$n3", media3.ToLowerInvariant()), ("$at", now));

            string userEditedJson = """{"BirthPlace":{"source":"User","updatedAt":"2026-12-06T00:00:00Z","userEdited":true}}""";
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(10,'Solo Scraper','SOLO SCRAPER','Scraper','MetaTube','{}',$at,$at),(11,'Shared Scraper','SHARED SCRAPER','Scraper','MetaTube','{}',$at,$at),(12,'Custom Solo','CUSTOM SOLO','User','User','{}',$at,$at),(13,'Edited Scraper','EDITED SCRAPER','Scraper','MetaTube',$json,$at,$at),(14,'Offline Linked','OFFLINE LINKED','Scraper','MetaTube','{}',$at,$at)",
                ("$json", userEditedJson), ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES(1,10,0),(1,11,1),(2,11,0),(1,12,2),(1,13,3),(3,14,0)");
            await ExecuteAsync(conn,
                "INSERT INTO Images(Id,MovieId,ActorId,ImageType,FilePath,IsPrimary,Ownership,IsLocked,IsDerived,CreatedAt,UpdatedAt) VALUES(100,NULL,10,'ActorAvatar',$p,1,'Provider',0,0,$at,$at)",
                ("$p", avatarPath), ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO ImageCacheEntries(Id,MovieId,ActorId,SourceImagePath,CachePath,CacheKind,Width,Height,FileSize,CreatedAt) VALUES(200,NULL,10,$src,$cache,'Thumb',128,128,3,$at)",
                ("$src", avatarPath), ("$cache", cachePath), ("$at", now));
        }

        MovieDeletePreview preview = await writer.PreviewDeleteMovieAsync(1);
        await writer.DeleteMovieAsync(1, new(preview.ConfirmationToken));

        await using var verify = await OpenAsync();
        // Solo scraper actor (10) becomes 0-movie -> cleaned automatically
        Assert.Equal(0L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=10"));
        // Shared actor (11), User custom actor (12), userEdited actor (13), and offline-linked actor (14) survive
        Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=11"));
        Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=12"));
        Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=13"));
        Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=14"));

        // Deleted actor's local avatar and cache paths are retained in RetainedResources (OriginalMovieId IS NULL) and not deleted from disk
        Assert.True(File.Exists(avatarPath));
        Assert.True(File.Exists(cachePath));
        Assert.Equal(2L, await ScalarAsync(verify, "SELECT COUNT(*) FROM RetainedResources WHERE OriginalMovieId IS NULL AND Path IN ($a,$c)", ("$a", avatarPath), ("$c", cachePath)));
    }

    [Fact]
    public async Task ExecuteMissingMoviesPurge_CleansNewlyOrphanedScraperActorAndPreservesCustomActor()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        string missingFile = Path.Combine(root, "missing-purge.mp4");

        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'Main',1,'Online',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt) VALUES(20,'PURGE-01','Missing Movie',600,1,'Scraped',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(20,20,1,$p,$n,'missing-purge.mp4','.mp4',1,'Video','Local',1,'Missing',$at,$at)",
                ("$p", missingFile), ("$n", missingFile.ToLowerInvariant()), ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,CreatedAt,UpdatedAt) VALUES(21,'Purge Orphan Scraper','PURGE ORPHAN SCRAPER','Scraper','MetaTube',$at,$at),(22,'Purge Orphan Custom','PURGE ORPHAN CUSTOM','User','User',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES(20,21,0),(20,22,1)");
        }

        MissingMoviesPurgePreview preview = await libraryWorkflow.PreviewMissingMoviesPurgeAsync(new(ProtectRatedOrFavorite: false));
        Assert.True(preview.TargetDeleteCount >= 1);
        MissingMoviesPurgeResult res = await libraryWorkflow.ExecuteMissingMoviesPurgeAsync(
            new(null, null, null, null, false, preview.ConfirmationToken, preview.TargetDeleteCount));
        Assert.Equal(1, res.DeletedMovies);

        await using var verify = await OpenAsync();
        Assert.Equal(0L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=21"));
        Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=22"));
    }

    [Fact]
    public async Task PreviewAndCleanEmptyActors_EnforcesFiltersExclusionsTokenAndToctouGuard()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt) VALUES(300,'LIVE-01','Live Movie',600,1,'Scraped',$at,$at)",
                ("$at", now));
            string editedJson = """{"Description":{"source":"User","updatedAt":"2026-12-06T00:00:00Z","userEdited":true}}""";
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(31,'Empty Scraper A','EMPTY SCRAPER A','Scraper','MetaTube','{}',$at,$at),(32,'Empty Scraper B','EMPTY SCRAPER B','Scraper','MetaTube','{}',$at,$at),(33,'Empty Custom','EMPTY CUSTOM','User','User','{}',$at,$at),(34,'Empty Edited','EMPTY EDITED','Scraper','MetaTube',$edited,$at,$at),(35,'Toctou Race Actor','TOCTOU RACE ACTOR','Scraper','MetaTube','{}',$at,$at)",
                ("$edited", editedJson), ("$at", now));
        }

        // Default preview excludes User custom (33) and UserEdited (34)
        EmptyActorCleanPreviewDto defaultPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: false, includeUserEdited: false);
        Assert.Equal(5, defaultPreview.TotalEmpty);
        Assert.Equal(3, defaultPreview.SystemCount);
        Assert.Equal(1, defaultPreview.CustomCount);
        Assert.Equal(1, defaultPreview.UserEditedCount);
        Assert.Equal(3, defaultPreview.EligibleCount);
        Assert.DoesNotContain(defaultPreview.Items, x => x.Id is 33 or 34);

        // Include both -> all 5 appear
        EmptyActorCleanPreviewDto allPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: true, includeUserEdited: true);
        Assert.Equal(5, allPreview.EligibleCount);

        // Wrong include flags rejected (burns that single-use token, so use a separate preview)
        EmptyActorCleanPreviewDto mismatchPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: false, includeUserEdited: false);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            catalog.CleanEmptyActorsAsync(new(mismatchPreview.ConfirmationToken, IncludeCustom: true, IncludeUserEdited: false)));

        // Simulate TOCTOU: Actor 35 becomes linked to Movie 300 between preview and execute
        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES(300,35,0)");
        }

        // Execute defaultPreview while excluding Actor 32 -> deletes 31, skips 35 via TOCTOU guard, preserves excluded 32 & protected 33/34
        EmptyActorCleanResultDto cleanRes = await catalog.CleanEmptyActorsAsync(new(
            ConfirmationToken: defaultPreview.ConfirmationToken,
            IncludeCustom: false,
            IncludeUserEdited: false,
            ExcludedIds: [32L],
            AllMatching: true));

        Assert.Equal(1, cleanRes.DeletedCount);
        Assert.True(cleanRes.SkippedCount >= 1);

        await using (var verify = await OpenAsync()) {
            Assert.Equal(0L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=31"));
            Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=32"));
            Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=33"));
            Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=34"));
            Assert.Equal(1L, await ScalarAsync(verify, "SELECT COUNT(*) FROM Actors WHERE Id=35"));
        }

        // Reusing already-consumed token must throw
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            catalog.CleanEmptyActorsAsync(new(defaultPreview.ConfirmationToken, AllMatching: true)));

        // Including custom + userEdited cleans remaining 32, 33, 34
        EmptyActorCleanPreviewDto secondPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: true, includeUserEdited: true);
        Assert.Equal(3, secondPreview.EligibleCount);
        EmptyActorCleanResultDto secondRes = await catalog.CleanEmptyActorsAsync(new(
            ConfirmationToken: secondPreview.ConfirmationToken,
            IncludeCustom: true,
            IncludeUserEdited: true,
            AllMatching: true));
        Assert.Equal(3, secondRes.DeletedCount);
    }

    [Fact]
    public async Task CleanAndDeleteActor_ImmediatelyDeletesExclusiveManagedAvatarWhenStorageConfigured()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        string mediaStorage = Path.Combine(root, "MediaStorage");
        string avatarExclusive = Path.Combine(mediaStorage, "Actors", "exclusive-actor.jpg");
        string avatarShared = Path.Combine(mediaStorage, "Actors", "shared-actor.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(avatarExclusive)!);
        await File.WriteAllBytesAsync(avatarExclusive, [1, 2, 3, 4]);
        await File.WriteAllBytesAsync(avatarShared, [5, 6, 7, 8]);

        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(501,'Empty Solo','EMPTY SOLO','Scraper','MetaTube','{}',$at,$at),(502,'Keep Shared','KEEP SHARED','Scraper','MetaTube','{}',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Images(Id,MovieId,ActorId,ImageType,FilePath,IsPrimary,Ownership,IsLocked,IsDerived,CreatedAt,UpdatedAt) VALUES(510,NULL,501,'ActorAvatar',$p1,1,'Provider',0,0,$at,$at),(511,NULL,501,'ActorAvatar',$p2,0,'Provider',0,0,$at,$at),(512,NULL,502,'ActorAvatar',$p2,1,'Provider',0,0,$at,$at)",
                ("$p1", avatarExclusive), ("$p2", avatarShared), ("$at", now));
        }

        var resolver = new MediaStoragePathResolver(Database, root, runtimeRootOverride: mediaStorage);
        var immediateCatalog = new ActorCatalogService(Database, orphanImageRoot: mediaStorage, mediaStorageResolver: resolver);
        EmptyActorCleanPreviewDto preview = await immediateCatalog.PreviewEmptyActorsCleanAsync();
        Assert.Contains(preview.Items, i => i.Id == 501);

        EmptyActorCleanResultDto res = await immediateCatalog.CleanEmptyActorsAsync(new(preview.ConfirmationToken, ActorIds: [501]));
        Assert.Equal(1, res.DeletedCount);
        Assert.False(File.Exists(avatarExclusive));
        Assert.True(File.Exists(avatarShared));
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await SqlitePriority.ConfigureForegroundConnectionAsync(conn, SqliteOpenMode.ReadWrite);
        return conn;
    }

    private static async Task<long> ScalarAsync(SqliteConnection conn, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task ExecuteAsync(SqliteConnection conn, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}

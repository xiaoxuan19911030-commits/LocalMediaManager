using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CrossEntryLockConsistencyTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-cross-entry-locks", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(root, recursive: true); } catch { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task TagMergeRespectsMovieTagExclusions()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenAsync()) {
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(1,'TAG-001','Movie 1',0,0,'pending','Test',$at,$at),
                      (2,'TAG-002','Movie 2',0,0,'pending','Test',$at,$at);
                INSERT INTO TagCategories(Id,Name,NormalizedName,SortOrder,IsSystem,CreatedAt,UpdatedAt)
                VALUES(10,'自定义标签','自定义标签',1,0,$at,$at);
                INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt)
                VALUES(101,'SourceTag','sourcetag','User',10,$at,$at),
                      (102,'TargetTag','targettag','User',10,$at,$at);
                INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,101,$at),(2,101,$at);
                INSERT INTO MovieTagExclusions(MovieId,TagId,CreatedAt) VALUES(1,102,$at);
                """, ("$at", at));
        }

        var service = new TagCatalogService(Database);
        TagMergeMutationResult result = await service.MergeAsync(new([101, 102], "TargetTag", 10));

        Assert.True(result.Changed);
        await using var verify = await OpenAsync();
        Assert.Equal(0, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1 AND TagId=102"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=2 AND TagId=102"));
    }

    [Fact]
    public async Task LegacyActorAvatarScanDoesNotCreateCompetingPrimaryAlongsideUserAvatar()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        string actressesDir = Path.Combine(mediaStorage, "Actresses");
        Directory.CreateDirectory(actressesDir);
        string userAvatar = Path.Combine(actressesDir, "custom-user-avatar.jpg");
        string legacyAvatar = Path.Combine(actressesDir, "TestActress.jpg");
        WriteValidJpeg(userAvatar, 80, 80, SKColors.Navy);
        WriteValidJpeg(legacyAvatar, 80, 80, SKColors.DarkRed);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenAsync()) {
            await ExecuteAsync(db, """
                INSERT INTO Actors(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt)
                VALUES(1,'TestActress','TESTACTRESS','User',$at,$at);
                INSERT INTO Images(MovieId,ActorId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,ValidationStatus,ValidatedAt,CreatedAt,UpdatedAt)
                VALUES(NULL,1,'ActorAvatar',$userAvatar,1,'LocalReplace','User',1,'Valid',$at,$at,$at);
                """, ("$userAvatar", userAvatar), ("$at", at));
        }

        await using var assets = new ImageAssetService(Database, mediaStorage);
        long imported = await assets.ImportLegacyActorAssetsAsync();
        Assert.Equal(1, imported);

        await using var verify = await OpenAsync();
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM Images WHERE ActorId=1 AND ImageType='ActorAvatar' AND IsPrimary=1"));
        Assert.Equal(userAvatar, await ScalarTextAsync(verify, "SELECT FilePath FROM Images WHERE ActorId=1 AND ImageType='ActorAvatar' AND IsPrimary=1"));
        Assert.Equal(0, await ScalarAsync(verify, "SELECT IsPrimary FROM Images WHERE ActorId=1 AND FilePath=$legacy", ("$legacy", legacyAvatar)));
    }

    [Fact]
    public async Task ImageWorkflowNeverDemotesOrCompetesWithLockedPrimary()
    {
        string mediaStorage = Path.Combine(root, "MediaStorage");
        Directory.CreateDirectory(mediaStorage);
        string lockedPoster = Path.Combine(mediaStorage, "IMG-001-locked-poster.jpg");
        string lockedCard = Path.Combine(mediaStorage, "IMG-001-locked-card.jpg");
        string sourceFanart = Path.Combine(mediaStorage, "IMG-001-fanart.jpg");
        WriteValidJpeg(lockedPoster, 300, 420, SKColors.DarkGreen);
        WriteValidJpeg(lockedCard, 300, 420, SKColors.DarkBlue);
        WriteValidJpeg(sourceFanart, 600, 400, SKColors.Crimson);

        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenAsync()) {
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,CoverSource,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(1,'IMG-001','Locked Images','Uploaded',0,0,'pending','Test',$at,$at);
                INSERT INTO Images(MovieId,ActorId,ImageType,FilePath,IsPrimary,SourceProvider,Ownership,IsLocked,ValidationStatus,ValidatedAt,CreatedAt,UpdatedAt)
                VALUES(1,NULL,'Poster',$poster,1,'LocalReplace','User',1,'Valid',$at,$at,$at),
                      (1,NULL,'GeneratedCard',$card,1,'LocalReplace','User',1,'Valid',$at,$at,$at),
                      (1,NULL,'Fanart',$fanart,1,'Provider','Provider',0,'Valid',$at,$at,$at);
                """, ("$poster", lockedPoster), ("$card", lockedCard), ("$fanart", sourceFanart), ("$at", at));
        }

        var resolver = new MediaStoragePathResolver(Database, root, mediaStorage);
        var workflow = new ImageWorkflowService(Database, mediaStorage, resolver);
        await workflow.CropCardAsync(1, new(null, 0.7, "center"));

        await using var verify = await OpenAsync();
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='GeneratedCard' AND IsPrimary=1"));
        Assert.Equal(lockedCard, await ScalarTextAsync(verify, "SELECT FilePath FROM Images WHERE MovieId=1 AND ImageType='GeneratedCard' AND IsPrimary=1"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT IsLocked FROM Images WHERE MovieId=1 AND ImageType='GeneratedCard' AND FilePath=$card", ("$card", lockedCard)));
    }

    [Fact]
    public async Task MetadataSyncOverwriteRespectsManualLocksOnRelationFields()
    {
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (var db = await OpenAsync()) {
            await ExecuteAsync(db, """
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(1,'REL-001','Manual Rel Movie',0,0,'pending','Test',$at,$at);
                INSERT INTO Genres(Id,Name,NormalizedName) VALUES(1,'KeepGenre','KEEPGENRE');
                INSERT INTO MovieGenres(MovieId,GenreId) VALUES(1,1);
                INSERT INTO Series(Id,Name,NormalizedName) VALUES(1,'KeepSeries','KEEPSERIES');
                INSERT INTO MovieSeries(MovieId,SeriesId,SortOrder) VALUES(1,1,0);
                INSERT INTO Directors(Id,Name,NormalizedName) VALUES(1,'KeepDirector','KEEPDIRECTOR');
                INSERT INTO MovieDirectors(MovieId,DirectorId) VALUES(1,1);
                INSERT INTO Studios(Id,Name,NormalizedName) VALUES(1,'KeepStudio','KEEPSTUDIO');
                INSERT INTO MovieStudios(MovieId,StudioId,RelationType) VALUES(1,1,'Studio');
                INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt)
                VALUES(1,'Genres',$at),(1,'Series',$at),(1,'Director',$at),(1,'Studio',$at);
                INSERT INTO Tasks(Id,TaskType,Status,Progress,TotalItems,CompletedItems,CreatedAt,CurrentMovieId)
                VALUES(1,'Sync','WritingMetadata',80,1,0,$at,1);
                """, ("$at", at));
        }

        var metadata = new ProviderMetadata(
            "MetaTube", "rel-001", "REL-001", "Provider Title", "Provider Plot",
            "ProviderDirector", "ProviderStudio", "ProviderPublisher", "ProviderSeries", 3600,
            "2026-02-02", null, ["ProviderGenre"], [], [],
            Rating: 4.5m, OriginalTitle: "Provider Orig",
            FieldSources: new Dictionary<string, string> {
                ["Genres"] = "MetaTube",
                ["Series"] = "MetaTube",
                ["Director"] = "MetaTube",
                ["Studio"] = "MetaTube",
            });

        await new MetadataWriteService(Database).ApplyAsync(
            1,
            new(1, "REL-001", "Manual Rel Movie", null, null, 0, null, null),
            metadata,
            new([], null, []),
            overwrite: true,
            CancellationToken.None);

        await using var verify = await OpenAsync();
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieGenres WHERE MovieId=1"));
        Assert.Equal("KeepGenre", await ScalarTextAsync(verify, "SELECT g.Name FROM Genres g JOIN MovieGenres mg ON mg.GenreId=g.Id WHERE mg.MovieId=1"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieSeries WHERE MovieId=1"));
        Assert.Equal("KeepSeries", await ScalarTextAsync(verify, "SELECT s.Name FROM Series s JOIN MovieSeries ms ON ms.SeriesId=s.Id WHERE ms.MovieId=1"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieDirectors WHERE MovieId=1"));
        Assert.Equal("KeepDirector", await ScalarTextAsync(verify, "SELECT d.Name FROM Directors d JOIN MovieDirectors md ON md.DirectorId=d.Id WHERE md.MovieId=1"));
        Assert.Equal(1, await ScalarAsync(verify, "SELECT COUNT(*) FROM MovieStudios WHERE MovieId=1"));
        Assert.Equal("KeepStudio", await ScalarTextAsync(verify, "SELECT s.Name FROM Studios s JOIN MovieStudios ms ON ms.StudioId=s.Id WHERE ms.MovieId=1"));
    }

    private async Task<SqliteConnection> OpenAsync()
    {
        var db = new SqliteConnection($"Data Source={Database}");
        await db.OpenAsync();
        return db;
    }

    private static async Task ExecuteAsync(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<string?> ScalarTextAsync(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return Convert.ToString(await cmd.ExecuteScalarAsync());
    }

    private static void WriteValidJpeg(string path, int width, int height, SKColor color)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color);
        using SKImage img = SKImage.FromBitmap(bitmap);
        using SKData encoded = img.Encode(SKEncodedImageFormat.Jpeg, 90);
        File.WriteAllBytes(path, encoded.ToArray());
    }
}

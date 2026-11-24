using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CustomActorCatalogTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-custom-actor-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private ActorCatalogService catalog = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        catalog = new ActorCatalogService(Database);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task CategoryCrudReorderDeleteAndCustomActorCreatePromoteMergeDeleteWork()
    {
        IReadOnlyList<ActorCategoryDto> initial = await catalog.ReadGroupsAsync();
        Assert.Equal(4, initial.Count);

        var (newCatId, createCatRes) = await catalog.CreateCategoryAsync(new("推特精选博主"));
        Assert.True(createCatRes.Changed);
        Assert.True(newCatId > 0);

        MutationResult renamedCat = await catalog.UpdateCategoryAsync(newCatId, new("精选博主"));
        Assert.True(renamedCat.Changed);

        MutationResult reordered = await catalog.ReorderCategoryAsync(newCatId, new(0));
        Assert.True(reordered.Changed);

        // Create custom actor with alias + auto movie linking
        await SeedSampleMoviesAsync();
        var (customId, promoted, linked, _) = await catalog.CreateCustomActorAsync(new("是小桃呢", "小桃,Xiaotao", CategoryId: newCatId, LinkMovieIds: [1]));
        Assert.False(promoted);
        Assert.Equal(1, linked);

        // Creating same-named scraped actor promotes it to Source='User' cleanly
        var (scrapedId, wasPromoted, linkedCount, _) = await catalog.CreateCustomActorAsync(new("小桃本尊", "小桃Alias", CategoryId: newCatId, LinkMovieIds: [2]));
        Assert.False(wasPromoted);
        Assert.Equal(1, linkedCount);

        // Non-empty category cannot be deleted
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.DeleteCategoryAsync(newCatId));

        // Promote existing scraped actor id=100 into newCatId
        var (promotedId, secondPromoted, promotedLinks, _) = await catalog.CreateCustomActorAsync(new("现有刮削演员", CategoryId: newCatId, LinkMovieIds: [2]));
        Assert.Equal(100L, promotedId);
        Assert.True(secondPromoted);
        Assert.Equal(1, promotedLinks);

        // Merge customId + scrapedId into "小桃"
        ActorMergeMutationResult merged = await catalog.MergeAsync(new([customId, scrapedId], "小桃", newCatId));
        Assert.True(merged.Changed);
        Assert.Equal(2, merged.MovieCount);

        // Move remaining actors out of newCatId so category can be deleted
        long defaultCatId = initial[0].Id;
        await catalog.AssignCategoryAsync(merged.TargetId, new(defaultCatId));
        await catalog.AssignCategoryAsync(promotedId, new(defaultCatId));
        MutationResult deletedCat = await catalog.DeleteCategoryAsync(newCatId);
        Assert.True(deletedCat.Changed);

        // Safe delete refuses while linked; once unlinked, delete confirms cleanly
        ImpactPreview preview = await catalog.PreviewDeleteAsync(merged.TargetId);
        Assert.Equal(2, preview.AffectedMovies);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.DeleteAsync(merged.TargetId, new(preview.ConfirmationToken)));
        await using (var unlinkConn = new SqliteConnection($"Data Source={Database}")) {
            await unlinkConn.OpenAsync();
            await ExecuteAsync(unlinkConn, "DELETE FROM MovieActors WHERE ActorId=$id", ("$id", merged.TargetId));
        }
        ImpactPreview cleanPreview = await catalog.PreviewDeleteAsync(merged.TargetId);
        Assert.Equal(0, cleanPreview.AffectedMovies);
        MutationResult deletedActor = await catalog.DeleteAsync(merged.TargetId, new(cleanPreview.ConfirmationToken));
        Assert.True(deletedActor.Changed);
        Assert.Null(await ProductReader.ReadActorAsync(Database, merged.TargetId));
    }

    [Fact]
    public async Task RecommendationsAdoptIgnoreAndProductReaderActorFiltersWork()
    {
        await SeedSampleMoviesAsync();

        // Global recommendations should detect folder ("跳跳羊"), title_bracket ("热带鱼"), western_pattern ("Skye West"), and NOT library root "media"
        IReadOnlyList<ActorRecommendationDto> global = await catalog.ReadRecommendationsAsync();
        Assert.DoesNotContain(global, r => r.Name == "media");
        Assert.Contains(global, r => r.Name == "跳跳羊" && r.Source == "folder");
        Assert.Contains(global, r => r.Name == "热带鱼" && r.Source == "title_bracket");
        Assert.Contains(global, r => r.Name == "Skye West" && r.Source == "western_pattern");

        // Movie-specific recommendations for movie 1
        IReadOnlyList<ActorRecommendationDto> movie1Recs = await catalog.ReadRecommendationsAsync(movieId: 1);
        Assert.Contains(movie1Recs, r => r.Name == "热带鱼");

        // Ignore one recommendation then verify it hides until cleared
        await catalog.IgnoreRecommendationsAsync(new(["热带鱼"]));
        IReadOnlyList<ActorRecommendationDto> afterIgnore = await catalog.ReadRecommendationsAsync();
        Assert.DoesNotContain(afterIgnore, r => r.Name == "热带鱼");
        await catalog.ClearIgnoredRecommendationsAsync();
        Assert.Contains(await catalog.ReadRecommendationsAsync(), r => r.Name == "热带鱼");

        // Adopt "热带鱼" into category 1 with movie linking enabled
        IReadOnlyList<ActorCategoryDto> categories = await catalog.ReadGroupsAsync();
        long catId = categories[0].Id;
        ActorRecommendationAdoptResult adopted = await catalog.AdoptRecommendationsAsync(new([
            new("热带鱼", "Redaiyu", catId, true, [1]),
            new("跳跳羊", null, catId, true, [2])
        ]));
        Assert.Equal(2, adopted.CreatedCount);
        Assert.Equal(2, adopted.LinkedRelations);

        // Filter via ProductReader.ReadEntitiesPageAsync:
        // categoryId = -1 -> only Source='User' (2 actors)
        EntityPageDto userOnly = await ProductReader.ReadEntitiesPageAsync(Database, "", "actors", "", "count", 48, 0, categoryId: -1);
        Assert.Equal(2, userOnly.Total);
        // categoryId = -2 -> only Scraper (actor 100)
        EntityPageDto scraperOnly = await ProductReader.ReadEntitiesPageAsync(Database, "", "actors", "", "count", 48, 0, categoryId: -2);
        Assert.Equal(1, scraperOnly.Total);
        Assert.Equal("现有刮削演员", scraperOnly.Items[0].Name);
        // categoryId = catId -> specific category (2 actors)
        EntityPageDto catOnly = await ProductReader.ReadEntitiesPageAsync(Database, "", "actors", "", "count", 48, 0, categoryId: catId);
        Assert.Equal(2, catOnly.Total);
        // Alias search matches "Redaiyu" -> finds "热带鱼"
        EntityPageDto aliasSearch = await ProductReader.ReadEntitiesPageAsync(Database, "", "actors", "Redaiyu", "count", 48, 0);
        Assert.Single(aliasSearch.Items);
        Assert.Equal("热带鱼", aliasSearch.Items[0].Name);
    }

    private async Task SeedSampleMoviesAsync()
    {
        string libRoot = Path.Combine(root, "media");
        Directory.CreateDirectory(Path.Combine(libRoot, "跳跳羊"));

        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        string at = DateTimeOffset.UtcNow.ToString("O");
        await ExecuteAsync(conn,
            "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt,LibraryType,IsFolder) VALUES(1,'国产短片',1,0,$at,$at,'Local',1)",
            ("$at", at));
        await ExecuteAsync(conn,
            "INSERT INTO LibraryFolders(Id,LibraryId,FolderPath,NormalizedPath,IsEnabled,CreatedAt,UpdatedAt) VALUES(1,1,$root,$normRoot,1,$at,$at)",
            ("$root", libRoot), ("$normRoot", libRoot.ToUpperInvariant()), ("$at", at));

        await ExecuteAsync(conn,
            "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'','【热带鱼】徐州极品小妹','',0,0,'pending','Test',$at,$at)",
            ("$at", at));
        await ExecuteAsync(conn,
            "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'','长腿嫩妻','',0,0,'pending','Test',$at,$at)",
            ("$at", at));
        await ExecuteAsync(conn,
            "INSERT INTO Movies(Id,Code,Title,ReleaseDate,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(3,'','Blacked - Skye West - Night Show','',0,0,'pending','Test',$at,$at)",
            ("$at", at));

        string p1 = Path.Combine(libRoot, "热带鱼-徐州极品小妹.mp4");
        string p2 = Path.Combine(libRoot, "跳跳羊", "长腿嫩妻.mp4");
        string p3 = Path.Combine(libRoot, "Blacked - Skye West - Night Show.mp4");
        await ExecuteAsync(conn,
            "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'热带鱼-徐州极品小妹.mp4','.mp4',10,'Video','Local',1,'Present',0,$at,$at)",
            ("$p", p1), ("$n", p1.ToUpperInvariant()), ("$at", at));
        await ExecuteAsync(conn,
            "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(2,2,1,$p,$n,'长腿嫩妻.mp4','.mp4',10,'Video','Local',1,'Present',0,$at,$at)",
            ("$p", p2), ("$n", p2.ToUpperInvariant()), ("$at", at));
        await ExecuteAsync(conn,
            "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(3,3,1,$p,$n,'Blacked - Skye West - Night Show.mp4','.mp4',10,'Video','Local',1,'Present',0,$at,$at)",
            ("$p", p3), ("$n", p3.ToUpperInvariant()), ("$at", at));

        await ExecuteAsync(conn,
            "INSERT INTO Actors(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(100,'现有刮削演员','现有刮削演员','Scraper',NULL,$at,$at)",
            ("$at", at));
    }

    private static async Task ExecuteAsync(SqliteConnection conn, string sql, params (string, object?)[] parameters)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}

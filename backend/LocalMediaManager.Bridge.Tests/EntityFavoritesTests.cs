using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class EntityFavoritesTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-entity-favorites-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private ProductWriter writer = null!;
    private ActorCatalogService catalog = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.Combine(root, "data"));
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
        writer = new ProductWriter(Database);
        catalog = new ActorCatalogService(Database);
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public async Task SetEntityFavorite_SupportsFourAllowedTypesRejectsTagsAndSeriesAndReadsDetailAndFilteredLists()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        string mediaPath = Path.Combine(root, "SONE-201.mp4");
        await File.WriteAllBytesAsync(mediaPath, [1, 2, 3, 4]);

        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'Main',1,'Online',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt) VALUES(1,'SONE-201','Movie One',1200,1,'Scraped',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(1,1,1,$p,$n,'SONE-201.mp4','.mp4',4,'Video','Local',1,'Present',$at,$at)",
                ("$p", mediaPath), ("$n", mediaPath.ToLowerInvariant()), ("$at", now));

            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(10,'Actor Fav','ACTOR FAV','Scraper','MetaTube','{}',$at,$at),(11,'Actor Plain','ACTOR PLAIN','Scraper','MetaTube','{}',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Genres(Id,Name,NormalizedName) VALUES(20,'Genre Fav','GENRE FAV'),(21,'Genre Plain','GENRE PLAIN')");
            await ExecuteAsync(conn,
                "INSERT INTO Studios(Id,Name,NormalizedName) VALUES(30,'Studio Fav','STUDIO FAV'),(31,'Studio Plain','STUDIO PLAIN')");
            await ExecuteAsync(conn,
                "INSERT INTO Directors(Id,Name,NormalizedName) VALUES(40,'Director Fav','DIRECTOR FAV'),(41,'Director Plain','DIRECTOR PLAIN')");
            await ExecuteAsync(conn,
                "INSERT INTO Series(Id,Name,NormalizedName) VALUES(50,'Series Item','SERIES ITEM')");
            await ExecuteAsync(conn,
                "INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(60,'Custom Tag','CUSTOM TAG','User',$at,$at)",
                ("$at", now));

            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES(1,10,0),(1,11,1)");
            await ExecuteAsync(conn, "INSERT INTO MovieGenres(MovieId,GenreId) VALUES(1,20),(1,21)");
            await ExecuteAsync(conn, "INSERT INTO MovieStudios(MovieId,StudioId) VALUES(1,30),(1,31)");
            await ExecuteAsync(conn, "INSERT INTO MovieDirectors(MovieId,DirectorId) VALUES(1,40),(1,41)");
            await ExecuteAsync(conn, "INSERT INTO MovieSeries(MovieId,SeriesId) VALUES(1,50)");
            await ExecuteAsync(conn, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,60,$at)", ("$at", now));
        }

        // Unsupported types rejected
        foreach (string rejected in new[] { "tag", "tags", "custom-tags", "movie-tags", "unknown" }) {
            await Assert.ThrowsAsync<ArgumentException>(() => writer.SetEntityFavoriteAsync(rejected, 50, true));
        }
        // Missing entity ID rejected
        await Assert.ThrowsAsync<KeyNotFoundException>(() => writer.SetEntityFavoriteAsync("actor", 99999, true));

        // Allowed 5 types succeed + idempotent repeat reports Changed=false
        EntityFavoriteResultDto actorOn = await writer.SetEntityFavoriteAsync("actors", 10, true);
        Assert.Equal("actor", actorOn.EntityType);
        Assert.True(actorOn.Favorite);
        Assert.True(actorOn.Changed);
        Assert.False((await writer.SetEntityFavoriteAsync("actor", 10, true)).Changed);

        Assert.True((await writer.SetEntityFavoriteAsync("genre", 20, true)).Changed);
        Assert.True((await writer.SetEntityFavoriteAsync("studio", 30, true)).Changed);
        Assert.True((await writer.SetEntityFavoriteAsync("director", 40, true)).Changed);
        Assert.True((await writer.SetEntityFavoriteAsync("series", 50, true)).Changed);
        Assert.False((await writer.SetEntityFavoriteAsync("series", 50, true)).Changed);

        // Movie detail populates IsFavorite for the 5 supported types only
        MovieDetailDto? detail = await ProductReader.ReadMovieAsync(Database, "http://127.0.0.1:47831", 1);
        Assert.NotNull(detail);
        Assert.True(detail!.Actors.Single(a => a.Id == 10).IsFavorite);
        Assert.False(detail.Actors.Single(a => a.Id == 11).IsFavorite);
        Assert.True(detail.Genres.Single(g => g.Id == 20).IsFavorite);
        Assert.False(detail.Genres.Single(g => g.Id == 21).IsFavorite);
        Assert.True(detail.Studios.Single(s => s.Id == 30).IsFavorite);
        Assert.False(detail.Studios.Single(s => s.Id == 31).IsFavorite);
        Assert.True(detail.Directors.Single(d => d.Id == 40).IsFavorite);
        Assert.False(detail.Directors.Single(d => d.Id == 41).IsFavorite);
        Assert.All(detail.Tags, t => Assert.False(t.IsFavorite));
        Assert.True(detail.Series.Single(s => s.Id == 50).IsFavorite);

        // Actor detail reflects IsFavorite
        ActorDetailDto? actorDetail = await ProductReader.ReadActorAsync(Database, 10);
        ActorDetailDto? plainActorDetail = await ProductReader.ReadActorAsync(Database, 11);
        Assert.True(actorDetail!.IsFavorite);
        Assert.False(plainActorDetail!.IsFavorite);

        // ReadEntitiesPageAsync: favoriteOnly=true filters strictly
        EntityPageDto favActorsPage = await ProductReader.ReadEntitiesPageAsync(Database, "http://127.0.0.1:47831", "actors", "", "count", 20, 0, favoriteOnly: true);
        Assert.Equal(1, favActorsPage.Total);
        Assert.Single(favActorsPage.Items);
        Assert.Equal(10, favActorsPage.Items[0].Id);
        Assert.True(favActorsPage.Items[0].IsFavorite);

        // Series supports favoriteOnly=true while custom-tags stays excluded
        EntityPageDto favSeriesPage = await ProductReader.ReadEntitiesPageAsync(Database, "http://127.0.0.1:47831", "series", "", "count", 20, 0, favoriteOnly: true);
        Assert.Equal(1, favSeriesPage.Total);
        Assert.Single(favSeriesPage.Items);
        Assert.Equal(50, favSeriesPage.Items[0].Id);
        Assert.True(favSeriesPage.Items[0].IsFavorite);
        EntityPageDto favTagsPage = await ProductReader.ReadEntitiesPageAsync(Database, "http://127.0.0.1:47831", "custom-tags", "", "count", 20, 0, favoriteOnly: true);
        Assert.Equal(0, favTagsPage.Total);

        // sort="favorite" puts favorited entity first
        EntityPageDto sortedGenres = await ProductReader.ReadEntitiesPageAsync(Database, "http://127.0.0.1:47831", "genres", "", "favorite", 20, 0);
        Assert.Equal(2, sortedGenres.Total);
        Assert.Equal(20, sortedGenres.Items[0].Id);
        Assert.True(sortedGenres.Items[0].IsFavorite);
        Assert.False(sortedGenres.Items[1].IsFavorite);

        // ReadAllEntitiesPageAsync with favoriteOnly includes genres,studios,directors,series and excludes custom-tags
        AllEntitiesPageDto allFavs = await ProductReader.ReadAllEntitiesPageAsync(
            Database, "http://127.0.0.1:47831", "", "favorite", 50, 0,
            types: "genres,studios,directors,series,custom-tags",
            favoriteOnly: true);
        Assert.Equal(4, allFavs.Total);
        Assert.Equal(4, allFavs.Items.Count);
        Assert.All(allFavs.Items, item => Assert.True(item.IsFavorite));
        Assert.Contains(allFavs.Items, item => item.EntityType == "series" && item.Id == 50);
        Assert.DoesNotContain(allFavs.Items, item => item.EntityType == "custom-tags");

        // Unfavorite works cleanly
        EntityFavoriteResultDto actorOff = await writer.SetEntityFavoriteAsync("actor", 10, false);
        Assert.False(actorOff.Favorite);
        Assert.True(actorOff.Changed);
        Assert.False((await ProductReader.ReadActorAsync(Database, 10))!.IsFavorite);
    }

    [Fact]
    public async Task FavoritedActorIsProtectedFromAutoAndDefaultEmptyCleanupMigratedOnMergeAndRemovedOnClean()
    {
        string now = DateTimeOffset.UtcNow.ToString("O");
        string mediaPath = Path.Combine(root, "ABC-900.mp4");
        await File.WriteAllBytesAsync(mediaPath, [9, 9]);

        await using (var conn = await OpenAsync()) {
            await ExecuteAsync(conn,
                "INSERT INTO Libraries(Id,Name,IsEnabled,AvailabilityStatus,CreatedAt,UpdatedAt) VALUES(1,'Main',1,'Online',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt) VALUES(10,'ABC-900','Movie',600,1,'Scraped',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(10,10,1,$p,$n,'ABC-900.mp4','.mp4',2,'Video','Local',1,'Present',$at,$at)",
                ("$p", mediaPath), ("$n", mediaPath.ToLowerInvariant()), ("$at", now));
            await ExecuteAsync(conn,
                "INSERT INTO Actors(Id,Name,NormalizedName,Source,LegacySource,ProfileFieldSourcesJson,CreatedAt,UpdatedAt) VALUES(100,'Fav Scraper','FAV SCRAPER','Scraper','MetaTube','{}',$at,$at),(101,'Plain Scraper','PLAIN SCRAPER','Scraper','MetaTube','{}',$at,$at),(102,'Merge Source','MERGE SOURCE','Scraper','MetaTube','{}',$at,$at),(103,'Merge Target','MERGE TARGET','User','User','{}',$at,$at)",
                ("$at", now));
            await ExecuteAsync(conn, "INSERT INTO MovieActors(MovieId,ActorId,SortOrder) VALUES(10,100,0),(10,101,1)");
        }

        // Favorite actor 100 and actor 102
        await writer.SetEntityFavoriteAsync("actor", 100, true);
        await writer.SetEntityFavoriteAsync("actor", 102, true);

        // Deleting movie 10 auto-cleans 101 (unfavorited scraper), but protects 100 (favorited scraper)
        MovieDeletePreview delPreview = await writer.PreviewDeleteMovieAsync(10);
        await writer.DeleteMovieAsync(10, new(delPreview.ConfirmationToken));

        await using (var verifyDel = await OpenAsync()) {
            Assert.Equal(1L, await ScalarAsync(verifyDel, "SELECT COUNT(*) FROM Actors WHERE Id=100"));
            Assert.Equal(0L, await ScalarAsync(verifyDel, "SELECT COUNT(*) FROM Actors WHERE Id=101"));
        }

        // Merging 102 into 103 transfers actor favorite and deletes old row for 102
        ActorMergeMutationResult mergeRes = await catalog.MergeAsync(new([102L, 103L], "Merge Target"));
        Assert.Equal(103L, mergeRes.TargetId);
        await using (var verifyMerge = await OpenAsync()) {
            Assert.Equal(0L, await ScalarAsync(verifyMerge, "SELECT COUNT(*) FROM UserEntityFavorites WHERE EntityType='actor' AND EntityId=102"));
            Assert.Equal(1L, await ScalarAsync(verifyMerge, "SELECT COUNT(*) FROM UserEntityFavorites WHERE EntityType='actor' AND EntityId=103"));
        }

        // Default empty-actor preview protects favorited 100 & custom+favorited 103
        EmptyActorCleanPreviewDto defaultPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: false, includeUserEdited: false, includeFavorites: false);
        Assert.Equal(2, defaultPreview.FavoriteCount);
        Assert.Equal(0, defaultPreview.EligibleCount);

        // Including favorites but not custom includes only 100
        EmptyActorCleanPreviewDto favOnlyPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: false, includeUserEdited: false, includeFavorites: true);
        Assert.Equal(1, favOnlyPreview.EligibleCount);
        Assert.Single(favOnlyPreview.Items);
        Assert.Equal(100L, favOnlyPreview.Items[0].Id);
        Assert.True(favOnlyPreview.Items[0].IsFavorite);

        // Wrong includeFavorites flag rejected & consumes token
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            catalog.CleanEmptyActorsAsync(new(favOnlyPreview.ConfirmationToken, IncludeCustom: false, IncludeUserEdited: false, AllMatching: true, IncludeFavorites: false)));

        // Re-preview and clean actor 100 explicitly -> removes actor AND UserEntityFavorites row
        EmptyActorCleanPreviewDto cleanPreview = await catalog.PreviewEmptyActorsCleanAsync(includeCustom: false, includeUserEdited: false, includeFavorites: true);
        EmptyActorCleanResultDto cleanRes = await catalog.CleanEmptyActorsAsync(new(
            cleanPreview.ConfirmationToken,
            IncludeCustom: false,
            IncludeUserEdited: false,
            AllMatching: true,
            IncludeFavorites: true));
        Assert.Equal(1, cleanRes.DeletedCount);

        await using var verifyClean = await OpenAsync();
        Assert.Equal(0L, await ScalarAsync(verifyClean, "SELECT COUNT(*) FROM Actors WHERE Id=100"));
        Assert.Equal(0L, await ScalarAsync(verifyClean, "SELECT COUNT(*) FROM UserEntityFavorites WHERE EntityType='actor' AND EntityId=100"));

        // Custom DeleteAsync removes favorite for actor 103 as well
        ImpactPreview actorDelPreview = await catalog.PreviewDeleteAsync(103);
        await catalog.DeleteAsync(103, new(actorDelPreview.ConfirmationToken));
        Assert.Equal(0L, await ScalarAsync(verifyClean, "SELECT COUNT(*) FROM UserEntityFavorites WHERE EntityType='actor' AND EntityId=103"));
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

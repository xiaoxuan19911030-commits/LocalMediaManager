using System.Security.Cryptography;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class TagSuggestionTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-tag-suggestions", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "isolated.db");
    private TagCatalogService Service => new(Database);

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "0001_InitialSchema.sql")));
        for (int id = 1; id <= 12; id++)
            await ExecuteAsync($"INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES({id},'TEST-{id}','Test {id}',0,0,'unknown','Test','2026-01-01','2026-01-01')");
        await ExecuteAsync("""
            INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'Actor','actor','Test','2026-01-01','2026-01-01'),(2,'Actor 2','actor 2','Test','2026-01-01','2026-01-01');
            INSERT INTO Series(Id,Name,NormalizedName) VALUES(1,'Series','series');
            INSERT INTO Genres(Id,Name,NormalizedName) VALUES(1,'Genre','genre'),(2,'Genre 2','genre 2');
            INSERT INTO Studios(Id,Name,NormalizedName) VALUES(1,'Studio','studio');
            """);
    }

    [Theory]
    [InlineData("MovieActors", "ActorId", "同演员")]
    [InlineData("MovieSeries", "SeriesId", "同系列")]
    [InlineData("MovieGenres", "GenreId", "相同刮削标签")]
    public async Task EachEvidenceTypeCanRecommendWithoutSaving(string table, string key, string reason)
    {
        await RelateAsync(table, key, [1, 2, 3, 4, 5]);
        await TagAsync(1, "推荐", "User", [2, 3]); // Exactly 50% of the four peer films.
        byte[] before = SHA256.HashData(await File.ReadAllBytesAsync(Database));
        var suggestion = Assert.Single(await Service.ReadSuggestionsAsync(1));
        Assert.Equal(1L, suggestion.Id);
        Assert.Equal(2, suggestion.EvidenceMovies);
        Assert.Equal(reason, suggestion.Reason);
        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(Database)));
    }

    [Fact]
    public async Task UnrelatedEvidenceDoesNotDiluteStrongActorSupport()
    {
        await RelateAsync("MovieActors", "ActorId", [1, 2, 3]);
        await RelateAsync("MovieGenres", "GenreId", [1, 4, 5, 6, 7, 8, 9, 10]);
        await TagAsync(1, "演员关联", "User", [2, 3]);
        var suggestion = Assert.Single(await Service.ReadSuggestionsAsync(1));
        Assert.Equal("同演员", suggestion.Reason);
        Assert.Equal(2, suggestion.EvidenceMovies);
    }

    [Fact]
    public async Task MultipleReasonsAndMatchingRelationsCountEachMovieOnce()
    {
        await RelateAsync("MovieActors", "ActorId", [1, 2, 3]);
        await RelateAsync("MovieActors", "ActorId", [1, 2, 3], 2);
        await RelateAsync("MovieSeries", "SeriesId", [1, 2, 3]);
        await RelateAsync("MovieGenres", "GenreId", [1, 2, 3]);
        await RelateAsync("MovieGenres", "GenreId", [1, 2, 3], 2);
        await TagAsync(1, "多重关联", "LegacyLabel", [2, 3]);
        var suggestion = Assert.Single(await Service.ReadSuggestionsAsync(1));
        Assert.Equal(2, suggestion.EvidenceMovies);
        Assert.Equal("同演员、同系列、相同刮削标签", suggestion.Reason);
    }

    [Fact]
    public async Task SingleSampleAndBelowHalfSupportAreNotRecommended()
    {
        await RelateAsync("MovieActors", "ActorId", [1, 2, 3, 4, 5, 6]);
        await TagAsync(1, "单样本", "User", [2]);
        await TagAsync(2, "比例不足", "User", [2, 3]);
        await TagAsync(3, "仅当前影片", "User", [1]);
        Assert.Empty(await Service.ReadSuggestionsAsync(1));
    }

    [Fact]
    public async Task RatingStatusAndProviderTagsAreExcluded()
    {
        await RelateAsync("MovieActors", "ActorId", [1, 2, 3]);
        string[] protectedNames = ["五星", "四星", "三星", "二星", "一星", "已收藏", "我的收藏", "新加入"];
        for (int index = 0; index < protectedNames.Length; index++)
            await TagAsync(index + 1, protectedNames[index], "User", [2, 3]);
        await TagAsync(20, "来源标签", "Provider", [2, 3]);
        await TagAsync(21, "系统标签", "System", [2, 3]);
        await TagAsync(22, "个人标签", "User", [2, 3]);
        Assert.Equal(22L, Assert.Single(await Service.ReadSuggestionsAsync(1)).Id);
    }

    [Fact]
    public async Task StudioAndDirectorDoNotCreateEvidence()
    {
        // Director tables deliberately have matching metadata but are not recommendation inputs.
        await ExecuteAsync("CREATE TABLE Directors(Id INTEGER PRIMARY KEY,Name TEXT); CREATE TABLE MovieDirectors(MovieId INTEGER,DirectorId INTEGER); INSERT INTO Directors VALUES(1,'Director'); INSERT INTO MovieDirectors VALUES(1,1),(2,1),(3,1)");
        await RelateAsync("MovieStudios", "StudioId", [1, 2, 3]);
        await TagAsync(1, "无可靠依据", "User", [2, 3]);
        Assert.Empty(await Service.ReadSuggestionsAsync(1));
        Assert.Empty(await Service.ReadSuggestionsAsync(999));
    }

    [Fact]
    public async Task MissingDatabaseIsNotCreatedByRecommendationRead()
    {
        string missing = Path.Combine(root, "missing.db");
        await Assert.ThrowsAsync<SqliteException>(() => new TagCatalogService(missing).ReadSuggestionsAsync(1));
        Assert.False(File.Exists(missing));
    }

    private async Task RelateAsync(string table, string key, int[] movies, int metadataId = 1)
    {
        foreach (int movie in movies)
            await ExecuteAsync($"INSERT INTO {table}(MovieId,{key}) VALUES({movie},{metadataId})");
    }

    private async Task TagAsync(long id, string name, string source, int[] movies)
    {
        await using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES($id,$name,$name,$source,'2026-01-01','2026-01-01')";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$source", source);
        await command.ExecuteNonQueryAsync();
        foreach (int movie in movies)
        {
            command.CommandText = "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES($movie,$id,'2026-01-01')";
            command.Parameters.Clear();
            command.Parameters.AddWithValue("$movie", movie);
            command.Parameters.AddWithValue("$id", id);
            await command.ExecuteNonQueryAsync();
        }
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection($"Data Source={Database};Pooling=False");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) Directory.Delete(root, true);
        return Task.CompletedTask;
    }
}

using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MediaStoragePathResolverTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-media-storage-path-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "media.db");
    private string InstallRoot => Path.Combine(root, "Local Media Manager Next");
    private string MediaRoot => Path.Combine(root, "MediaStorage");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(InstallRoot);
        await using SqliteConnection connection = await OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0010_DeletedMovieRatings.sql", "0011_RemoveRatingRetentionClearSetting.sql", "0012_MediaStorageSettings.sql", "0015_LibraryTypesAndLocalMedia.sql" })
        {
            await using SqliteCommand command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        await ExecuteAsync(connection, "UPDATE AppSettings SET ValueJson=$root WHERE Key='mediaStorage.rootPath'", ("$root", System.Text.Json.JsonSerializer.Serialize(MediaRoot)));
        await InsertMovieAsync(connection, 1, "ABC-123", "Example Movie");
    }

    [Theory]
    [InlineData("Poster", "", "poster.jpg", null)]
    [InlineData("Thumbnail", "", "thumb.jpg", null)]
    [InlineData("Fanart", "", "fanart.jpg", null)]
    [InlineData("GeneratedCard", "", "ABC-123-wallcrop.jpg", null)]
    [InlineData("Preview", "extrafanart", "ABC-123-preview-02.jpg", 2)]
    [InlineData("Screenshot", "extrafanart", "ABC-123-screenshot-02.jpg", 2)]
    [InlineData("GIF", "extrafanart", "ABC-123.gif", null)]
    [InlineData("NFO", "", "ABC-123.nfo", null)]
    public async Task ResolvesAllResourcesUnderMovieFolder(string type, string subDir, string fileName, int? index)
    {
        string extension = type is "GIF" ? ".gif" : type is "NFO" ? ".nfo" : ".jpg";
        MediaStorageResourcePath result = await Resolver().ResolveForMovieAsync(1, type, extension, index);
        string expected = string.IsNullOrEmpty(subDir)
            ? Path.Combine(MediaRoot, "ABC-123", fileName)
            : Path.Combine(MediaRoot, "ABC-123", subDir, fileName);
        Assert.Equal(expected, result.FullPath);
        Assert.Equal("ABC-123", result.MovieFolder);
    }

    [Fact]
    public async Task ManagedSubtitlesLiveInMovieRootAndLegacySubtitlesDirectoryStaysReadable()
    {
        string movieDir = Path.Combine(MediaRoot, "ABC-123");
        string legacySubDir = Path.Combine(movieDir, "subtitles");
        Directory.CreateDirectory(legacySubDir);
        string rootSub = Path.Combine(movieDir, "ABC-123-C.zh.srt");
        string legacySub = Path.Combine(legacySubDir, "ABC-123-C.chs.srt");
        await File.WriteAllTextAsync(rootSub, "1\n");
        await File.WriteAllTextAsync(legacySub, "1\n");

        MediaStoragePathResolver resolver = Resolver();
        Assert.Equal(movieDir, await resolver.ResolveMovieSubtitleDirectoryAsync(1));

        IReadOnlyList<string> dirs = await resolver.ResolveMovieSubtitleDirectoriesAsync(1);
        Assert.Equal(movieDir, dirs[0]);
        Assert.Contains(Path.Combine(movieDir, "subtitles"), dirs);
        Assert.Contains(Path.Combine(MediaRoot, "MOVIE-1"), dirs);
        Assert.Contains(Path.Combine(MediaRoot, "MOVIE-1", "subtitles"), dirs);

        // New Emby location (movie root) and the legacy managed subtitles/ subdir are both readable.
        string[] readableFiles = dirs
            .SelectMany(dir => Directory.Exists(dir) ? Directory.GetFiles(dir) : Array.Empty<string>())
            .ToArray();
        Assert.Contains(rootSub, readableFiles);
        Assert.Contains(legacySub, readableFiles);
    }

    [Fact]
    public async Task RuntimeRootIsRespected()
    {
        string dockerRoot = Path.Combine(root, "docker-volume", "MediaStorage");
        MediaStorageResourcePath result = await new MediaStoragePathResolver(Database, InstallRoot, dockerRoot).ResolveForMovieAsync(1, "Poster", ".png");
        Assert.Equal(Path.Combine(dockerRoot, "ABC-123", "poster.png"), result.FullPath);
    }

    [Fact]
    public async Task ResolveDoesNotCreateDirectoriesUntilWriteIsRequested()
    {
        MediaStorageResourcePath result = await Resolver().ResolveForMovieAsync(1, "Poster", ".jpg");
        Assert.False(Directory.Exists(Path.GetDirectoryName(result.FullPath)!));
        Resolver().EnsureDirectoryForWrite(result.FullPath);
        Assert.True(Directory.Exists(Path.GetDirectoryName(result.FullPath)!));
    }

    [Theory]
    [InlineData("sone-454", "SONE-454")]
    [InlineData("abw-001", "ABW-001")]
    public void NormalizeMovieNumberUsesFixedUpperCasePolicy(string input, string expected) => Assert.Equal(expected, MetadataNamingPolicy.NormalizeMovieNumber(input, 1));

    public Task DisposeAsync() { try { Directory.Delete(root, true); } catch { } return Task.CompletedTask; }
    private MediaStoragePathResolver Resolver() => new(Database, InstallRoot);
    private async Task<SqliteConnection> OpenAsync() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static Task InsertMovieAsync(SqliteConnection connection, long id, string code, string title) => ExecuteAsync(connection, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES($id,$code,$title,0,0,'pending','Test',$at,$at)", ("$id", id), ("$code", code), ("$title", title), ("$at", DateTimeOffset.UtcNow.ToString("O")));
    private static async Task ExecuteAsync(SqliteConnection connection, string sql, params (string Name, object? Value)[] parameters) { await using SqliteCommand command = connection.CreateCommand(); command.CommandText = sql; foreach ((string name, object? value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value); await command.ExecuteNonQueryAsync(); }
}

using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using System.Xml.Linq;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class NfoWorkflowTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-nfo-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string Video => Path.Combine(root, "media", "SPECIAL-001.mp4");
    private string InstallRoot => Path.Combine(root, "Local Media Manager Next");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Video)!);
        await File.WriteAllBytesAsync(Video, [0, 1, 2, 3]);
        Directory.CreateDirectory(InstallRoot);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql", "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql", "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0012_MediaStorageSettings.sql", "0013_DirectorMetadata.sql" }) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        string at = DateTimeOffset.UtcNow.ToString("O");
        await Execute(connection, "INSERT INTO Movies(Id,Code,Title,OriginalTitle,Description,ReleaseDate,DurationSeconds,ProviderRating,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SPECIAL-001','标题 & <测试>','Original \"Title\"','Unicode 简介：日本語', '2026-07-16',5400,4.25,1,'complete','Test',$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,$path,$path,'SPECIAL-001.mp4','.mp4',4,'Video','Local',1,'Present',5400,$at,$at)", ("$path", Video), ("$at", at));
        await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'演员 A','演员 A','Test',$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,1,'',0)");
        await Execute(connection, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(1,'自定义标签','自定义标签','User',$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,1,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO Genres(Id,Name,NormalizedName) VALUES(1,'剧情','剧情'); INSERT INTO MovieGenres(MovieId,GenreId) VALUES(1,1)");
        await Execute(connection, "INSERT INTO Series(Id,Name,NormalizedName) VALUES(1,'系列 Ω','系列 Ω'); INSERT INTO MovieSeries(MovieId,SeriesId,SortOrder) VALUES(1,1,0)");
        await Execute(connection, "INSERT INTO Studios(Id,Name,NormalizedName) VALUES(1,'厂商 & Co','厂商 & CO'); INSERT INTO MovieStudios(MovieId,StudioId,RelationType) VALUES(1,1,'Studio')");
    }

    [Fact]
    public async Task ExportAndParseRoundTripPreservesUnicodeRelationshipsAndEscaping()
    {
        var exporter = new MovieNfoExporter(Service());
        NfoPreview preview = await exporter.PreviewAsync(1);
        NfoMutationResult result = await exporter.ExportAsync(1, preview.ConfirmationToken, false);
        NfoData parsed = await NfoService.ParseAsync(result.Path);

        Assert.True(result.Changed); Assert.Equal("LMM", result.Ownership); Assert.False(result.Locked);
        Assert.Equal(Path.ChangeExtension(Video, ".nfo"), result.Path);
        Assert.Equal("标题 & <测试>", parsed.Title); Assert.Equal("Original \"Title\"", parsed.OriginalTitle);
        Assert.Equal("Unicode 简介：日本語", parsed.Plot); Assert.Equal(4.25, parsed.Rating);
        Assert.Contains("演员 A", parsed.Actors); Assert.Contains("自定义标签", parsed.Tags);
        Assert.Contains("剧情", parsed.Genres); Assert.Contains("系列 Ω", parsed.Series);
        Assert.Equal("厂商 & Co", parsed.Studio);
        await using SqliteConnection verify = await Open();
        Assert.Equal("LMM", await Text(verify, "SELECT Ownership FROM NfoDocuments WHERE MovieId=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT IsLocked FROM NfoDocuments WHERE MovieId=1"));
    }

    [Fact]
    public async Task ExportRemovesInvalidXmlControlsWithoutChangingSavedMetadata()
    {
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, "UPDATE Movies SET Description=$description WHERE Id=1", ("$description", "介绍\u0003继续"));
            await Execute(connection, "UPDATE Genres SET Name=$name WHERE Id=1", ("$name", "场景\u0003测试"));
        }

        var exporter = new MovieNfoExporter(Service());
        NfoPreview preview = await exporter.PreviewAsync(1);
        NfoMutationResult result = await exporter.ExportAsync(1, preview.ConfirmationToken, false);
        NfoData parsed = await NfoService.ParseAsync(result.Path);

        Assert.Equal("介绍继续", parsed.Plot);
        Assert.Contains("场景测试", parsed.Genres);
        await using SqliteConnection verify = await Open();
        Assert.Equal("介绍\u0003继续", await Text(verify, "SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal("场景\u0003测试", await Text(verify, "SELECT Name FROM Genres WHERE Id=1"));
    }

    [Fact]
    public async Task SQLiteExporterUsesSavedLocalImagePaths()
    {
        string imageDirectory = Path.Combine(root, "images");
        Directory.CreateDirectory(imageDirectory);
        string poster = Path.Combine(imageDirectory, "poster.jpg");
        string fanart = Path.Combine(imageDirectory, "fanart.jpg");
        string actor = Path.Combine(imageDirectory, "actor.jpg");
        await File.WriteAllBytesAsync(poster, [1]);
        await File.WriteAllBytesAsync(fanart, [2]);
        await File.WriteAllBytesAsync(actor, [3]);
        await using (SqliteConnection connection = await Open()) {
            string at = DateTimeOffset.UtcNow.ToString("O");
            await Execute(connection, "INSERT INTO Images(MovieId,ImageType,FilePath,SourceUrl,IsPrimary,CreatedAt,UpdatedAt,Ownership,ValidationStatus) VALUES(1,'Poster',$path,'https://example.invalid/poster.jpg',1,$at,$at,'Provider','Valid')", ("$path", poster), ("$at", at));
            await Execute(connection, "INSERT INTO Images(MovieId,ImageType,FilePath,SourceUrl,IsPrimary,CreatedAt,UpdatedAt,Ownership,ValidationStatus) VALUES(1,'Fanart',$path,'https://example.invalid/fanart.jpg',1,$at,$at,'Provider','Valid')", ("$path", fanart), ("$at", at));
            await Execute(connection, "INSERT INTO Images(ActorId,ImageType,FilePath,SourceUrl,IsPrimary,CreatedAt,UpdatedAt,Ownership,ValidationStatus) VALUES(1,'ActorAvatar',$path,'https://example.invalid/actor.jpg',1,$at,$at,'Provider','Valid')", ("$path", actor), ("$at", at));
        }
        var exporter = new MovieNfoExporter(Service());
        NfoPreview preview = await exporter.PreviewAsync(1);
        NfoMutationResult result = await exporter.ExportAsync(1, preview.ConfirmationToken, false);
        string xml = await File.ReadAllTextAsync(result.Path);

        Assert.DoesNotContain("https://example.invalid", xml);
        Assert.Contains(poster, xml);
        Assert.Contains(fanart, xml);
        Assert.Contains(actor, xml);
        XDocument document = XDocument.Parse(xml);
        Assert.Equal(actor, document.Root!.Element("actor")!.Element("thumb")!.Value);
    }

    [Fact]
    public async Task ExistingUserNfoIsPreservedWhenExportTargetsMovieDirectory()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        const string original = "<?xml version=\"1.0\" encoding=\"utf-8\"?><movie><title>User title</title><id>SPECIAL-001</id></movie>";
        await File.WriteAllTextAsync(path, original);
        var service = Service();

        NfoPreview preview = await service.PreviewExportAsync(1);
        NfoMutationResult exported = await service.ExportAsync(1, preview.ConfirmationToken);

        Assert.False(exported.Changed);
        Assert.Equal(path, exported.Path);
        Assert.Equal(original, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ImportFillsEmptyFieldsButReportsAndPreservesConflicts()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        await File.WriteAllTextAsync(path, """
            <?xml version="1.0" encoding="utf-8"?>
            <movie><title>Conflicting title</title><id>OTHER-999</id><plot>Imported plot</plot>
            <actor><name>演员 B</name></actor><tag>导入标签</tag><genre>喜剧</genre></movie>
            """);
        await using (SqliteConnection connection = await Open())
            await Execute(connection, "UPDATE Movies SET Description=NULL,NfoPath=$path WHERE Id=1", ("$path", path));
        var service = Service();

        NfoPreview preview = await service.PreviewImportAsync(1);
        NfoMutationResult result = await service.ImportAsync(1, preview.ConfirmationToken);

        Assert.Contains("标题", preview.Conflicts); Assert.Contains("番号", preview.Conflicts);
        Assert.True(result.Changed); Assert.Equal("User", result.Ownership); Assert.True(result.Locked);
        await using SqliteConnection verify = await Open();
        Assert.Equal("SPECIAL-001", await Text(verify, "SELECT Code FROM Movies WHERE Id=1"));
        Assert.Equal("标题 & <测试>", await Text(verify, "SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal("Imported plot", await Text(verify, "SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Actors a JOIN MovieActors ma ON ma.ActorId=a.Id WHERE ma.MovieId=1 AND a.Name='演员 B'"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Tags t JOIN MovieTags mt ON mt.TagId=t.Id WHERE mt.MovieId=1 AND t.Name='导入标签'"));
    }

    [Fact]
    public async Task ImportedNfoCountsAsMetadataSourceWhenSyncHasNotRun()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        await File.WriteAllTextAsync(path, "<movie><title>NFO source</title><id>SPECIAL-001</id></movie>");
        await using (SqliteConnection connection = await Open())
            await Execute(connection, "UPDATE Movies SET IsScraped=0,ScrapeStatus='pending',NfoPath=$path WHERE Id=1", ("$path", path));

        var service = Service();
        NfoPreview preview = await service.PreviewImportAsync(1);
        await service.ImportAsync(1, preview.ConfirmationToken);

        MovieDetailDto? movie = await ProductReader.ReadMovieAsync(Database, "http://localhost", 1);

        Assert.NotNull(movie);
        Assert.Equal("partial", movie.MetadataStatus.State);
        Assert.Equal("缺少信息", movie.MetadataStatus.Label);
        await using SqliteConnection verify = await Open();
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM NfoDocuments WHERE MovieId=1"));
    }

    [Fact]
    public async Task MalformedNfoDoesNotModifyDatabase()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        await File.WriteAllTextAsync(path, "<movie><title>broken");
        await using (SqliteConnection connection = await Open())
            await Execute(connection, "UPDATE Movies SET NfoPath=$path WHERE Id=1", ("$path", path));
        var service = Service();

        await Assert.ThrowsAsync<InvalidDataException>(() => service.PreviewImportAsync(1));

        await using SqliteConnection verify = await Open();
        Assert.Equal("标题 & <测试>", await Text(verify, "SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM NfoDocuments"));
    }

    [Fact]
    public async Task AutomaticProviderWriteUsesMediaStorageNfoDirectory()
    {
        var service = Service();
        var movie = new SyncMovie(1, "SPECIAL-001", "标题", null, null, 0, Video, null);
        var metadata = new ProviderMetadata("MetaTube", "provider-id", "SPECIAL-001", "Provider title", null,
            null, null, null, null, null, null, null, [], [], []);

        (string? path, bool created) = await service.WriteAsync(movie, metadata, CancellationToken.None);

        Assert.True(created);
        Assert.Equal(Path.Combine(root, "Local Media Manager Next Data", "MediaStorage", "SPECIAL-001", "SPECIAL-001.nfo"), path);
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(Path.ChangeExtension(Video, ".nfo")));
    }

    [Fact]
    public async Task AutomaticWriteFailureLeavesNoDocumentOrTemporaryFile()
    {
        string blockedOutput = Path.Combine(root, "blocked-output");
        await File.WriteAllTextAsync(blockedOutput, "this path is a file");
        var service = Service();
        await using (SqliteConnection configure = await Open())
            await Execute(configure, "UPDATE AppSettings SET ValueJson=$root WHERE Key='mediaStorage.rootPath'", ("$root", System.Text.Json.JsonSerializer.Serialize(blockedOutput)));
        var movie = new SyncMovie(1, "SPECIAL-001", "标题", null, null, 0, Video, null);
        var metadata = new ProviderMetadata("MetaTube", "provider-id", "SPECIAL-001", "Provider title", null,
            null, null, null, null, null, null, null, [], [], []);

        await Assert.ThrowsAnyAsync<IOException>(() => service.WriteAsync(movie, metadata, CancellationToken.None));

        await using SqliteConnection verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM NfoDocuments"));
        Assert.Empty(Directory.EnumerateFiles(root, "*.lmm-write", SearchOption.AllDirectories));
        Assert.Equal("this path is a file", await File.ReadAllTextAsync(blockedOutput));
    }

    [Fact]
    public async Task ImportRespectsMovieManualEditsAndTagExclusions()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        await File.WriteAllTextAsync(path, """
            <movie>
              <id>SPECIAL-001</id>
              <title>NFO New Title</title>
              <plot>NFO New Plot</plot>
              <actor><name>NFO Actor</name></actor>
              <tag>ExcludedTag</tag>
              <tag>AllowedTag</tag>
            </movie>
            """);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, """
                CREATE TABLE IF NOT EXISTS MovieManualEdits(MovieId INTEGER NOT NULL, FieldName TEXT NOT NULL, UpdatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, FieldName));
                CREATE TABLE IF NOT EXISTS MovieTagExclusions(MovieId INTEGER NOT NULL, TagId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, TagId));
                """);
            await Execute(connection, "UPDATE Movies SET Title='User Title',Description='User Plot' WHERE Id=1");
            await Execute(connection, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CreatedAt,UpdatedAt) VALUES(50,'ExcludedTag','EXCLUDEDTAG','User',$at,$at)", ("$at", at));
            await Execute(connection, "INSERT INTO MovieTagExclusions(MovieId,TagId,CreatedAt) VALUES(1,50,$at)", ("$at", at));
            await Execute(connection, "INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Title',$at),(1,'Description',$at),(1,'Actors',$at)", ("$at", at));
            await Execute(connection, "UPDATE AppSettings SET ValueJson='false' WHERE Key='nfo.import.fillEmptyOnly'");
        }

        var service = Service();
        NfoPreview preview = await service.PreviewImportAsync(1);
        NfoMutationResult imported = await service.ImportAsync(1, preview.ConfirmationToken);

        Assert.True(imported.Changed);
        await using SqliteConnection verify = await Open();
        Assert.Equal("User Title", await Text(verify, "SELECT Title FROM Movies WHERE Id=1"));
        Assert.Equal("User Plot", await Text(verify, "SELECT Description FROM Movies WHERE Id=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieActors ma JOIN Actors a ON a.Id=ma.ActorId WHERE ma.MovieId=1 AND a.Name='NFO Actor'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1 AND TagId=50"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='AllowedTag'"));
    }

    [Fact]
    public async Task ImportRespectsMovieManualEditsOnGenresDirectorSeriesAndStudio()
    {
        string path = Path.ChangeExtension(Video, ".nfo");
        await File.WriteAllTextAsync(path, """
            <movie>
              <id>SPECIAL-001</id>
              <genre>NFO Genre</genre>
              <director>NFO Director</director>
              <set>NFO Series</set>
              <studio>NFO Studio</studio>
            </movie>
            """);
        string at = DateTimeOffset.UtcNow.ToString("O");
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection, """
                CREATE TABLE IF NOT EXISTS MovieManualEdits(MovieId INTEGER NOT NULL, FieldName TEXT NOT NULL, UpdatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, FieldName));
                CREATE TABLE IF NOT EXISTS MovieTagExclusions(MovieId INTEGER NOT NULL, TagId INTEGER NOT NULL, CreatedAt TEXT NOT NULL, PRIMARY KEY(MovieId, TagId));
                """);
            await Execute(connection, "INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Genres',$at),(1,'Director',$at),(1,'Series',$at),(1,'Studio',$at)", ("$at", at));
        }

        var service = Service();
        NfoPreview preview = await service.PreviewImportAsync(1);
        NfoMutationResult imported = await service.ImportAsync(1, preview.ConfirmationToken);

        Assert.True(imported.Changed);
        await using SqliteConnection verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieGenres mg JOIN Genres g ON g.Id=mg.GenreId WHERE mg.MovieId=1 AND g.Name='NFO Genre'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieDirectors WHERE MovieId=1"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieSeries ms JOIN Series s ON s.Id=ms.SeriesId WHERE ms.MovieId=1 AND s.Name='NFO Series'"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieStudios ms JOIN Studios s ON s.Id=ms.StudioId WHERE ms.MovieId=1 AND s.Name='NFO Studio'"));
    }

    [Fact]
    public async Task PreviewExportAppliesConfiguredOutputDirectoryConsistentlyWithExport()
    {
        string exportDir = Path.Combine(root, "exported-nfos");
        Directory.CreateDirectory(exportDir);
        await using (SqliteConnection connection = await Open()) {
            await Execute(connection,
                "INSERT OR REPLACE INTO AppSettings(Key,ValueJson,ValueType,UpdatedAt) VALUES('nfo.export.outputDirectory',$dir,'String',$at)",
                ("$dir", System.Text.Json.JsonSerializer.Serialize(exportDir)), ("$at", DateTimeOffset.UtcNow.ToString("O")));
        }

        var exporter = Service();
        NfoPreview preview = await exporter.PreviewExportAsync(1);
        Assert.StartsWith(exportDir, preview.Path, StringComparison.OrdinalIgnoreCase);

        NfoMutationResult result = await exporter.ExportAsync(1, preview.ConfirmationToken);
        Assert.True(result.Changed);
        Assert.Equal(preview.Path, result.Path);
        Assert.True(File.Exists(preview.Path));
    }

    public Task DisposeAsync() { try { Directory.Delete(root, true); } catch { } return Task.CompletedTask; }
    private NfoService Service() => new(Database, new MediaStoragePathResolver(Database, InstallRoot));
    private async Task<SqliteConnection> Open() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static async Task Execute(SqliteConnection connection, string sql, params (string, object?)[] values) { await using var command=connection.CreateCommand();command.CommandText=sql;foreach((string name,object? value) in values)command.Parameters.AddWithValue(name,value??DBNull.Value);await command.ExecuteNonQueryAsync(); }
    private static async Task<long> Scalar(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;return Convert.ToInt64(await command.ExecuteScalarAsync()??0L); }
    private static async Task<string?> Text(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;return(await command.ExecuteScalarAsync())?.ToString(); }
}

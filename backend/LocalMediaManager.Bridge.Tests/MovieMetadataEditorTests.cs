using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MovieMetadataEditorTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-meta-editor-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string InstallRoot => Path.Combine(root, "InstallRoot");
    private string ImageRoot => Path.Combine(root, "MediaStorage");
    private string MediaFile => Path.Combine(root, "media", "2024-06-25_SONE-248-C.mp4");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(MediaFile)!);
        await File.WriteAllBytesAsync(MediaFile, [0, 1, 2, 3]);
        Directory.CreateDirectory(InstallRoot);
        Directory.CreateDirectory(ImageRoot);

        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "migrations"), "*.sql")
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(file);
            await command.ExecuteNonQueryAsync();
        }
        await Execute(connection, "UPDATE AppSettings SET ValueJson=$root WHERE Key='mediaStorage.rootPath'",
            ("$root", System.Text.Json.JsonSerializer.Serialize(ImageRoot)));

        string at = DateTimeOffset.UtcNow.ToString("O");
        await Execute(connection, "INSERT INTO Libraries(Id,Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES(1,'标准库','Standard',1,0,$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO Movies(Id,Code,Title,OriginalTitle,Description,ReleaseDate,DurationSeconds,ProviderRating,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'SONE-248','初始标题','Original Name','初始简介','2024-06-25',3600,8.2,1,'complete','Test',$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,$path,$path,'2024-06-25_SONE-248-C.mp4','.mp4',4,'Video','Local',1,'Present',3600,$at,$at)", ("$path", MediaFile), ("$at", at));
        await Execute(connection, "INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,PlayCount,LastPositionSeconds,UpdatedAt,HasUserRating) VALUES(1,1,4,7,120,$at,1)", ("$at", at));
        await Execute(connection, "INSERT INTO Studios(Id,Name,NormalizedName) VALUES(1,'S1','S1'),(2,'S1 Label','S1 LABEL')");
        await Execute(connection, "INSERT INTO MovieStudios(MovieId,StudioId,RelationType) VALUES(1,1,'Studio'),(1,2,'Publisher')");
        await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,Alias,LegacySource,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(10,'河北彩伽','河北彩伽','河北彩花','Test','User',1,$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO Tags(Id,Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES(100,'旧标签','旧标签','User',1,$at,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1,100,$at)", ("$at", at));
        await Execute(connection, "INSERT INTO MovieManualEdits(MovieId,FieldName,UpdatedAt) VALUES(1,'Code',$at)", ("$at", at));
        await Execute(connection, "INSERT OR IGNORE INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES('五星','五星','System',1,$at,$at)", ("$at", at));
    }

    [Fact]
    public async Task ReadStateSaveAndWriteNfoPreserveUserStateAndAliasMatchActors()
    {
        MovieMetadataEditorService service = CreateService();
        MovieMetadataEditorStateDto initial = await service.ReadStateAsync(1);
        Assert.Equal("Standard", initial.LibraryType);
        Assert.Equal("S1", initial.Studio);
        Assert.Equal("S1 Label", initial.Publisher);
        Assert.Equal(4, initial.UserRating);
        Assert.True(initial.UserRatingSet);
        Assert.Contains("Code", initial.LockedFields);

        MovieMetadataEditorSaveResult saved = await service.SaveAsync(1, new MovieMetadataEditorSaveCommand(
            Code: "SONE-248",
            Title: "修订后标题",
            OriginalTitle: "修订后原名",
            ReleaseDate: "2024/07/01",
            RuntimeMinutes: 142,
            ProviderRating: 9.1,
            UserRating: 5,
            ClearUserRating: false,
            Studio: "MOODYZ",
            Director: "さもあり",
            Series: "完全主観",
            Publisher: "MOODYZ Label",
            Description: "更新后简介",
            Actors: ["河北彩花", "新晋演员"],
            Genres: ["中文字幕", "4K"],
            Tags: ["精选收藏"],
            LockedFields: ["Title", "Actors", "Genres"],
            WriteNfo: true,
            NfoPolicy: "auto"));

        Assert.True(saved.Changed);
        Assert.True(saved.NfoWritten);
        Assert.True(File.Exists(saved.NfoPath));

        MovieMetadataEditorStateDto after = await service.ReadStateAsync(1);
        Assert.Equal("修订后标题", after.Title);
        Assert.Equal("2024-07-01", after.ReleaseDate);
        Assert.Equal(142, after.RuntimeMinutes);
        Assert.Equal(9.1, after.ProviderRating);
        Assert.Equal(5, after.UserRating);
        Assert.Equal("MOODYZ", after.Studio);
        Assert.Equal("MOODYZ Label", after.Publisher);
        Assert.Equal("さもあり", after.Director);
        Assert.Equal("完全主観", after.Series);
        Assert.Equal(["河北彩伽", "新晋演员"], after.Actors);
        Assert.Contains("中文字幕", after.Genres);
        Assert.Contains("4K", after.Genres);
        Assert.Contains("精选收藏", after.Tags);
        Assert.DoesNotContain("旧标签", after.Tags);
        Assert.Equal(["Actors", "Genres", "Title"], after.LockedFields);

        NfoData parsedNfo = await NfoService.ParseAsync(saved.NfoPath!);
        Assert.Equal("修订后标题", parsedNfo.Title);
        Assert.Equal("MOODYZ", parsedNfo.Studio);
        Assert.Equal("MOODYZ Label", parsedNfo.Publisher);
        Assert.Equal("さもあり", parsedNfo.Director);
        Assert.Contains("河北彩伽", parsedNfo.Actors);

        await using SqliteConnection verify = await Open();
        Assert.Equal(1L, await Scalar(verify, "SELECT IsFavorite FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(7L, await Scalar(verify, "SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='五星'"));
        Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM MovieTagExclusions WHERE MovieId=1 AND TagId=100"));
        Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='MetadataEditorSave' AND EntityId=1"));
    }

    [Fact]
    public async Task SaveDropsLocksForClearedFieldsAndEmptyMovieActorsClearsActorsLock()
    {
        MovieMetadataEditorService service = CreateService();
        MovieMetadataEditorSaveResult saved = await service.SaveAsync(1, new MovieMetadataEditorSaveCommand(
            Code: "SONE-248",
            Title: "保留标题",
            OriginalTitle: "保留原名",
            ReleaseDate: "2024-06-25",
            RuntimeMinutes: 120,
            ProviderRating: 8.0,
            UserRating: null,
            ClearUserRating: false,
            Studio: "S1",
            Director: "保留导演",
            Series: "保留系列",
            Publisher: null,
            Description: "",
            Actors: [],
            Genres: [],
            Tags: [],
            LockedFields: ["Title", "Description", "Actors", "Genres"],
            WriteNfo: false,
            NfoPolicy: "none"));

        Assert.Equal(["Title"], saved.LockedFields);
        await using (SqliteConnection verify = await Open()) {
            Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1"));
            Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName='Title'"));
            Assert.Equal(0L, await Scalar(verify, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName IN ('Description','Actors','Genres')"));
        }

        ProductWriter writer = new(Database);
        await writer.SetMovieActorsAsync(1, new([10]));
        await using (SqliteConnection verify = await Open()) {
            Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName='Actors'"));
        }
        await writer.SetMovieActorsAsync(1, new([]));
        await using (SqliteConnection verify = await Open()) {
            Assert.Equal(0L, await Scalar(verify, "SELECT COUNT(*) FROM MovieManualEdits WHERE MovieId=1 AND FieldName='Actors'"));
        }
    }

    [Fact]
    public async Task ProtectedUserNfoRespectsSeparateOverwriteAndNonePolicies()
    {
        string existingNfo = Path.ChangeExtension(MediaFile, ".nfo");
        await File.WriteAllTextAsync(existingNfo, """
            <?xml version="1.0" encoding="utf-8"?>
            <movie>
              <title>外部原始标题</title>
              <num>SONE-248</num>
              <director>外部导演</director>
            </movie>
            """);

        MovieMetadataEditorService service = CreateService();
        MovieMetadataNfoImportDraftDto readDraft = await service.ReadFromNfoAsync(1);
        Assert.Equal("外部原始标题", readDraft.Title);
        Assert.Equal("外部导演", readDraft.Director);

        MovieMetadataEditorStateDto status = await service.ReadStateAsync(1);
        Assert.True(status.Nfo.HasNfo);
        Assert.Equal("User", status.Nfo.Ownership);
        Assert.True(status.Nfo.Locked);

        // Separate policy keeps original .nfo intact and writes .lmm.nfo
        MovieMetadataEditorSaveCommand cmd = new("SONE-248", "LMM 新标题", null, "2024-06-25", 120, 8.5, null, false,
            "S1", "新导演", null, null, null, ["河北彩伽"], ["4K"], [], ["Title"], true, "separate");
        MovieMetadataNfoPreviewResult preview = await service.RenderNfoPreviewAsync(1, cmd);
        Assert.EndsWith(".lmm.nfo", preview.TargetPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<title>LMM 新标题</title>", preview.Xml);

        MovieMetadataEditorSaveResult sepResult = await service.SaveAsync(1, cmd);
        Assert.True(sepResult.NfoWritten);
        Assert.EndsWith(".lmm.nfo", sepResult.NfoPath, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("外部原始标题", await File.ReadAllTextAsync(existingNfo));
        Assert.Contains("LMM 新标题", await File.ReadAllTextAsync(sepResult.NfoPath!));

        // None policy skips disk write
        MovieMetadataEditorSaveResult noneResult = await service.SaveAsync(1, cmd with { Title = "仅存库标题", WriteNfo = false, NfoPolicy = "none" });
        Assert.False(noneResult.NfoWritten);
        Assert.Contains("外部原始标题", await File.ReadAllTextAsync(existingNfo));

        // Overwrite policy explicitly updates existing .nfo
        MovieMetadataEditorSaveResult overResult = await service.SaveAsync(1, cmd with { Title = "显式覆盖标题", WriteNfo = true, NfoPolicy = "overwrite" });
        Assert.True(overResult.NfoWritten);
        Assert.Equal(existingNfo, overResult.NfoPath);
        Assert.Contains("显式覆盖标题", await File.ReadAllTextAsync(existingNfo));
    }

    [Fact]
    public async Task ParseFromFilenameExtractsCodeDateAndFeatures()
    {
        MovieMetadataEditorService service = CreateService();
        MovieMetadataFilenameParseResult parsed = await service.ParseFromFilenameAsync(1);

        Assert.Equal("SONE-248", parsed.Code);
        Assert.Equal("2024-06-25", parsed.ReleaseDate);
        Assert.Contains(FilenameSuffixTagService.SubtitleTag, parsed.Genres);
        Assert.Contains(FilenameSuffixTagService.SubtitleTag, parsed.Tags);
    }

    [Fact]
    public async Task ImageReplaceAllowsMultiPreviewAndExplicitOverwriteOfLockedPoster()
    {
        var workflow = new ImageWorkflowService(Database, ImageRoot, Resolver());
        string img1 = Path.Combine(root, "p1.png");
        string img2 = Path.Combine(root, "p2.png");
        string still1 = Path.Combine(root, "s1.png");
        string still2 = Path.Combine(root, "s2.png");
        await File.WriteAllBytesAsync(img1, CreatePng(40, 60, SKColors.Navy));
        await File.WriteAllBytesAsync(img2, CreatePng(40, 60, SKColors.Crimson));
        await File.WriteAllBytesAsync(still1, CreatePng(80, 45, SKColors.Teal));
        await File.WriteAllBytesAsync(still2, CreatePng(80, 45, SKColors.Gold));

        Assert.True((await workflow.ReplaceAsync(1, "Poster", img1)).Changed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => workflow.ReplaceAsync(1, "Poster", img2));
        Assert.True((await workflow.ReplaceAsync(1, "Poster", img2, allowOverwriteLocked: true)).Changed);

        // Multi-image Preview allows appending multiple locked user stills
        Assert.True((await workflow.ReplaceAsync(1, "Preview", still1, allowOverwriteLocked: true)).Changed);
        Assert.True((await workflow.ReplaceAsync(1, "Preview", still2, allowOverwriteLocked: true)).Changed);

        await using SqliteConnection verify = await Open();
        Assert.Equal(1L, await Scalar(verify, "SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Poster' AND IsPrimary=1"));
        Assert.Equal(2L, await Scalar(verify, "SELECT COUNT(*) FROM Images WHERE MovieId=1 AND ImageType='Preview'"));
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, true); } catch { }
        return Task.CompletedTask;
    }

    private MovieMetadataEditorService CreateService() =>
        new(Database, new NfoService(Database, Resolver()), new MovieNumberExtractor(FindMovieNumberRules()));

    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent) {
            string file = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("movie-number-rules.json");
    }

    private MediaStoragePathResolver Resolver() => new(Database, InstallRoot);
    private async Task<SqliteConnection> Open() { var c = new SqliteConnection($"Data Source={Database}"); await c.OpenAsync(); return c; }
    private static async Task Execute(SqliteConnection c, string sql, params (string, object?)[] p) { await using var cmd = c.CreateCommand(); cmd.CommandText = sql; foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value); await cmd.ExecuteNonQueryAsync(); }
    private static async Task<long> Scalar(SqliteConnection c, string sql) { await using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L); }
    private static byte[] CreatePng(int width, int height, SKColor color) { using var bitmap = new SKBitmap(width, height); using (var canvas = new SKCanvas(bitmap)) { canvas.Clear(color); } using SKImage image = SKImage.FromBitmap(bitmap); using SKData data = image.Encode(SKEncodedImageFormat.Png, 100); return data.ToArray(); }
}

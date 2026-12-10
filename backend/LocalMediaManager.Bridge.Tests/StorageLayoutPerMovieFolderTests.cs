using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class StorageLayoutPerMovieFolderTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-per-movie-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string MediaStorageRoot => Path.Combine(root, "MediaStorage");

    public StorageLayoutPerMovieFolderTests()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MediaStorageRoot);
        DatabaseUpgradeRunner.InitializeFreshAsync(root).GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(root)) Directory.Delete(root, true); } catch { }
    }

    private MediaStoragePathResolver CreateResolver() =>
        new(Database, root, MediaStorageRoot);

    private SettingsSaveCoordinator CreateCoordinator(MediaStoragePathResolver resolver) =>
        new(
            Database,
            root,
            Path.Combine(root, "legacy-absent.db"),
            new MetadataProviderSettingsService(Database),
            new NfoService(Database, resolver),
            new PlaybackSettingsService(Database, Path.Combine(root, "legacy-absent.db")),
            MediaStorageRoot);

    private LibraryWorkflowService CreateLibraryService() =>
        new(Database, new MovieNumberExtractor(FindMovieNumberRules()));

    private static string FindMovieNumberRules()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            string file = Path.Combine(current.FullName, "backend", "LocalMediaManager.Bridge", "movie-number-rules.json");
            if (File.Exists(file)) return file;
        }
        throw new FileNotFoundException("movie-number-rules.json");
    }

    private static byte[] CreatePng(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(color);
        using SKImage image = SKImage.FromBitmap(bitmap);
        using SKData data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static async Task<long> ScalarAsync(SqliteConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<string?> TextAsync(SqliteConnection conn, string sql)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    [Fact]
    public async Task OnboardingStatusRequiresZeroLibrariesAndZeroMoviesUntilConfirmed()
    {
        var resolver = CreateResolver();
        var coordinator = CreateCoordinator(resolver);

        StorageLayoutOnboardingStatusDto initial = await coordinator.ReadStorageLayoutOnboardingStatusAsync();
        Assert.True(initial.NeedsOnboarding);
        Assert.Equal("centralized", initial.CurrentMode);
        Assert.False(initial.Confirmed);
        Assert.Equal(0, initial.LibraryCount);
        Assert.Equal(0, initial.MovieCount);

        UnifiedSettingsDto settings = await coordinator.ReadAsync();
        UnifiedSettingsDto updated = settings with
        {
            MediaStorage = settings.MediaStorage with
            {
                RootPath = MediaStorageRoot,
                LayoutMode = "per_movie_folder",
                LayoutChoiceConfirmed = true,
            }
        };
        await coordinator.SaveAsync(updated, createMissingMediaStorageRoot: true);

        StorageLayoutOnboardingStatusDto afterSave = await coordinator.ReadStorageLayoutOnboardingStatusAsync();
        Assert.False(afterSave.NeedsOnboarding);
        Assert.Equal("per_movie_folder", afterSave.CurrentMode);
        Assert.True(afterSave.Confirmed);

        // Separate fresh DB with an existing library must skip onboarding even when unconfirmed.
        string root2 = Path.Combine(root, "existing-user");
        Directory.CreateDirectory(root2);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root2);
        string db2 = Path.Combine(root2, "data", "LocalMediaManager.db");
        string ms2 = Path.Combine(root2, "MediaStorage");
        Directory.CreateDirectory(ms2);
        await using (var conn = new SqliteConnection($"Data Source={db2}"))
        {
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('Legacy','Standard',1,0,'2026-12-09T00:00:00Z','2026-12-09T00:00:00Z')";
            await cmd.ExecuteNonQueryAsync();
        }
        var res2 = new MediaStoragePathResolver(db2, root2, ms2);
        var coord2 = new SettingsSaveCoordinator(db2, root2, Path.Combine(root2, "legacy-absent.db"), new MetadataProviderSettingsService(db2), new NfoService(db2, res2), new PlaybackSettingsService(db2, Path.Combine(root2, "legacy-absent.db")), ms2);
        StorageLayoutOnboardingStatusDto existingStatus = await coord2.ReadStorageLayoutOnboardingStatusAsync();
        Assert.False(existingStatus.NeedsOnboarding);
        Assert.Equal(1, existingStatus.LibraryCount);
    }

    [Fact]
    public async Task PerLibraryOverrideAndNonStandardLibrariesEnforceEffectiveLayoutRules()
    {
        var resolver = CreateResolver();
        var coordinator = CreateCoordinator(resolver);
        UnifiedSettingsDto settings = await coordinator.ReadAsync();
        await coordinator.SaveAsync(settings with
        {
            MediaStorage = settings.MediaStorage with
            {
                RootPath = MediaStorageRoot,
                LayoutMode = "per_movie_folder",
                LayoutChoiceConfirmed = true,
            }
        }, createMissingMediaStorageRoot: true);

        var libService = CreateLibraryService();
        string stdFolder1 = Path.Combine(root, "lib-std-inherit");
        string stdFolder2 = Path.Combine(root, "lib-std-central");
        string impFolder = Path.Combine(root, "lib-imported");
        Directory.CreateDirectory(stdFolder1);
        Directory.CreateDirectory(stdFolder2);
        Directory.CreateDirectory(impFolder);

        LibraryMutationResult stdInherit = await libService.CreateLibraryAsync(new("StdInherit", null, true, [new(stdFolder1)], "Standard", "LocalStorage", "inherit"));
        LibraryMutationResult stdCentral = await libService.CreateLibraryAsync(new("StdCentral", null, true, [new(stdFolder2)], "Standard", "LocalStorage", "centralized"));
        LibraryMutationResult imported = await libService.CreateLibraryAsync(new("ReadOnlyLib", null, true, [new(impFolder)], "Imported", "LocalStorage", "per_movie_folder"));

        IReadOnlyList<LibraryDto> libraries = await ProductReader.ReadLibrariesAsync(Database);
        Assert.Equal("per_movie_folder", libraries.Single(l => l.Id == stdInherit.Id).EffectiveStorageLayoutMode);
        Assert.Equal("centralized", libraries.Single(l => l.Id == stdCentral.Id).EffectiveStorageLayoutMode);
        LibraryDto importedDto = libraries.Single(l => l.Id == imported.Id);
        Assert.Equal("centralized", importedDto.EffectiveStorageLayoutMode);

        var migration = new StorageLayoutMigrationService(Database, resolver, new TaskLogService(Database));
        await Assert.ThrowsAsync<ArgumentException>(() => migration.PreviewAsync(new(imported.Id, "per_movie_folder", true)));
    }

    [Fact]
    public async Task PathResolverResolvesCanonicalPerMovieAssetsWallcropAndLooseFallback()
    {
        var resolver = CreateResolver();
        var coordinator = CreateCoordinator(resolver);
        UnifiedSettingsDto settings = await coordinator.ReadAsync();
        await coordinator.SaveAsync(settings with
        {
            MediaStorage = settings.MediaStorage with { RootPath = MediaStorageRoot, LayoutMode = "per_movie_folder", LayoutChoiceConfirmed = true }
        }, createMissingMediaStorageRoot: true);

        string libRoot = Path.Combine(root, "lib-resolve");
        string dedicatedDir = Path.Combine(libRoot, "ABC-001");
        Directory.CreateDirectory(dedicatedDir);
        string videoDedicated = Path.Combine(dedicatedDir, "ABC-001.mp4");
        string videoLoose = Path.Combine(libRoot, "LOOSE-001.mp4");
        await File.WriteAllBytesAsync(videoDedicated, [1, 2, 3]);
        await File.WriteAllBytesAsync(videoLoose, [1, 2, 3]);

        long dedId;
        long looseId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('ResolveLib','Standard',1,0,$at,$at);
                INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,IsEnabled,ScanMode,CreatedAt,UpdatedAt) VALUES(1,$libRoot,lower($libRoot),1,1,'normal',$at,$at);
                INSERT INTO Movies(Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES('ABC-001','Movie A',1,'done',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$libRoot", libRoot);
            dedId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var cmd2 = conn.CreateCommand();
            cmd2.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m1,1,$vd,lower($vd),'ABC-001.mp4','.mp4',3,'Video','Standard',1,'Present',$at,$at);
                INSERT INTO Movies(Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES('LOOSE-001','Loose',1,'done',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd2.Parameters.AddWithValue("$m1", dedId);
            cmd2.Parameters.AddWithValue("$vd", videoDedicated);
            cmd2.Parameters.AddWithValue("$at", now);
            looseId = Convert.ToInt64(await cmd2.ExecuteScalarAsync());

            await using var cmd3 = conn.CreateCommand();
            cmd3.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m2,1,$vl,lower($vl),'LOOSE-001.mp4','.mp4',3,'Video','Standard',1,'Present',$at,$at);
                """;
            cmd3.Parameters.AddWithValue("$m2", looseId);
            cmd3.Parameters.AddWithValue("$vl", videoLoose);
            cmd3.Parameters.AddWithValue("$at", now);
            await cmd3.ExecuteNonQueryAsync();
        }

        Assert.Equal(Path.Combine(dedicatedDir, "poster.jpg"), (await resolver.ResolveForMovieAsync(dedId, "Poster", ".jpg")).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "fanart.jpg"), (await resolver.ResolveForMovieAsync(dedId, "Fanart", ".jpg")).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "thumb.jpg"), (await resolver.ResolveForMovieAsync(dedId, "Thumbnail", ".jpg")).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "ABC-001.nfo"), (await resolver.ResolveForMovieAsync(dedId, "NFO", ".nfo")).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "extrafanart", "ABC-001-preview-01.jpg"), (await resolver.ResolveForMovieAsync(dedId, "Preview", ".jpg", 1)).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "extrafanart", "ABC-001-screenshot-02.jpg"), (await resolver.ResolveForMovieAsync(dedId, "Screenshot", ".jpg", 2)).FullPath);
        Assert.Equal(Path.Combine(dedicatedDir, "extrafanart", "ABC-001.gif"), (await resolver.ResolveForMovieAsync(dedId, "GIF", ".gif")).FullPath);

        string wallCropPath = (await resolver.ResolveForMovieAsync(dedId, "GeneratedCard", ".jpg")).FullPath;
        Assert.StartsWith(Path.GetFullPath(MediaStorageRoot), Path.GetFullPath(wallCropPath), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(Path.Combine(libRoot, "LOOSE-001-poster.jpg"), (await resolver.ResolveForMovieAsync(looseId, "Poster", ".jpg")).FullPath);
        Assert.Equal(Path.Combine(libRoot, "LOOSE-001.nfo"), (await resolver.ResolveForMovieAsync(looseId, "NFO", ".nfo")).FullPath);
    }

    [Fact]
    public async Task ImageWorkflowSubtitlesAndFileOrganizerIntegrateCleanlyInPerMovieFolderMode()
    {
        var resolver = CreateResolver();
        var coordinator = CreateCoordinator(resolver);
        UnifiedSettingsDto settings = await coordinator.ReadAsync();
        await coordinator.SaveAsync(settings with
        {
            MediaStorage = settings.MediaStorage with
            {
                RootPath = MediaStorageRoot,
                LayoutMode = "per_movie_folder",
                LayoutChoiceConfirmed = true,
                SubtitleAutoManageEnabled = true,
                SubtitleAutoManageMode = "move",
            }
        }, createMissingMediaStorageRoot: true);

        string libRoot = Path.Combine(root, "lib-int");
        string movieDir = Path.Combine(libRoot, "INT-001");
        Directory.CreateDirectory(movieDir);
        string videoPath = Path.Combine(movieDir, "INT-001.mp4");
        string subPath = Path.Combine(movieDir, "INT-001.zh.srt");
        string nfoPath = Path.Combine(movieDir, "INT-001.nfo");
        await File.WriteAllBytesAsync(videoPath, [1, 2, 3, 4, 5]);
        await File.WriteAllTextAsync(subPath, "1\n00:00:01,000 --> 00:00:02,000\nHi\n");
        await File.WriteAllTextAsync(nfoPath, "<movie><title>INT-001</title></movie>");

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Libraries(Name,LibraryType,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('IntLib','Standard',1,0,$at,$at);
                INSERT INTO LibraryFolders(LibraryId,FolderPath,NormalizedPath,IncludeSubfolders,IsEnabled,ScanMode,CreatedAt,UpdatedAt) VALUES(1,$libRoot,lower($libRoot),1,1,'normal',$at,$at);
                INSERT INTO Movies(Code,Title,NfoPath,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES('INT-001','Organized Title',$nfo,1,'done',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$at", now);
            cmd.Parameters.AddWithValue("$libRoot", libRoot);
            cmd.Parameters.AddWithValue("$nfo", nfoPath);
            movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var cmd2 = conn.CreateCommand();
            cmd2.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m,1,$vp,lower($vp),'INT-001.mp4','.mp4',5,'Video','Standard',1,'Present',$at,$at);
                INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,CreatedAt,UpdatedAt)
                VALUES($m,$nfo,'User',1,$at,$at);
                """;
            cmd2.Parameters.AddWithValue("$m", movieId);
            cmd2.Parameters.AddWithValue("$vp", videoPath);
            cmd2.Parameters.AddWithValue("$nfo", nfoPath);
            cmd2.Parameters.AddWithValue("$at", now);
            await cmd2.ExecuteNonQueryAsync();
        }

        // 1. ImageWorkflow Replace & Delete + Video protection
        string srcPngA = Path.Combine(root, "a.png");
        string srcPngB = Path.Combine(root, "b.png");
        byte[] bytesA = CreatePng(60, 90, SKColors.Purple);
        byte[] bytesB = CreatePng(60, 90, SKColors.Orange);
        await File.WriteAllBytesAsync(srcPngA, bytesA);
        await File.WriteAllBytesAsync(srcPngB, bytesB);

        var imageService = new ImageWorkflowService(Database, MediaStorageRoot, resolver);
        await imageService.ReplaceAsync(movieId, "Poster", srcPngA);
        string expectedPoster = Path.Combine(movieDir, "poster.png");
        Assert.True(File.Exists(expectedPoster));
        Assert.Equal(bytesA, await File.ReadAllBytesAsync(expectedPoster));

        await imageService.ReplaceAsync(movieId, "Poster", srcPngB, allowOverwriteLocked: true);
        Assert.Equal(bytesB, await File.ReadAllBytesAsync(expectedPoster));

        await imageService.ReplaceAsync(movieId, "Preview", srcPngA);
        long previewId;
        string previewPath;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            await using var pCmd = conn.CreateCommand();
            pCmd.CommandText = $"SELECT Id, FilePath FROM Images WHERE MovieId={movieId} AND ImageType='Preview' ORDER BY Id DESC LIMIT 1";
            await using var pr = await pCmd.ExecuteReaderAsync();
            Assert.True(await pr.ReadAsync());
            previewId = pr.GetInt64(0);
            previewPath = pr.GetString(1);
        }
        Assert.StartsWith(Path.Combine(movieDir, "extrafanart"), Path.GetFullPath(previewPath), StringComparison.OrdinalIgnoreCase);
        Assert.True(await resolver.IsInsideMovieManagedDirectoryAsync(movieId, previewPath));
        Assert.False(await resolver.IsInsideMovieManagedDirectoryAsync(movieId, videoPath));

        ImageDeletePreview delPreview = await imageService.PreviewDeleteAsync(previewId);
        Assert.True(delPreview.FileWillBeDeleted);
        await imageService.DeleteAsync(previewId, delPreview.ConfirmationToken);
        Assert.False(File.Exists(previewPath));

        // 2. Subtitle auto-manage does NOT delete or duplicate companion subtitle in per_movie_folder
        var subService = new VideoSubtitleService(Database, new FfmpegLocator(Database, root), new FfmpegPluginSettingsService(Database), new ResourceAccessTicketService(), resolver);
        SubtitleAutoManageSummary subSummary = await subService.AutoManageSidecarSubtitlesForLibrariesAsync([1], CancellationToken.None);
        Assert.True(File.Exists(subPath));
        Assert.False(Directory.Exists(Path.Combine(MediaStorageRoot, "INT-001", "subtitles")));
        Assert.Equal(0, subSummary.Copied);
        Assert.Equal(0, subSummary.Moved);

        // 3. FileOrganizer renames companion <VideoStem>.nfo alongside video in dedicated folder
        var organizer = new FileOrganizerService(Database, new TaskLogService(Database));
        OrganizerPreview orgPreview = await organizer.DryRunAsync(new([movieId], "{Code} - {Title}", movieDir));
        OrganizerLaunchResult orgLaunch = await organizer.ExecuteConfirmedAsync(orgPreview.TaskId, orgPreview.ConfirmationToken);
        await organizer.StartAsync(CancellationToken.None);
        try
        {
            string? status = null;
            for (int i = 0; i < 60 && status != "Completed"; i++)
            {
                await Task.Delay(50);
                await using var conn = new SqliteConnection($"Data Source={Database}");
                await conn.OpenAsync();
                status = await TextAsync(conn, $"SELECT Status FROM Tasks WHERE Id={orgLaunch.TaskId}");
            }
            Assert.Equal("Completed", status);
        }
        finally
        {
            await organizer.StopAsync(CancellationToken.None);
        }

        string expectedNewVideo = orgPreview.Items[0].DestinationPath;
        string expectedNewNfo = Path.Combine(movieDir, Path.GetFileNameWithoutExtension(expectedNewVideo) + ".nfo");
        Assert.True(File.Exists(expectedNewVideo));
        Assert.True(File.Exists(expectedNewNfo));
        Assert.False(File.Exists(nfoPath));
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            Assert.Equal(expectedNewNfo, await TextAsync(conn, $"SELECT NfoPath FROM Movies WHERE Id={movieId}"));
            Assert.Equal(expectedNewNfo, await TextAsync(conn, $"SELECT FilePath FROM NfoDocuments WHERE MovieId={movieId}"));
        }
    }

    [Fact]
    public async Task EndToEndMigrationMultiPartUncodedAuditRescanAndReverseMigrationWorkCleanly()
    {
        var resolver = CreateResolver();
        var libService = CreateLibraryService();
        string libRoot = Path.Combine(root, "lib-migrate");
        Directory.CreateDirectory(libRoot);

        LibraryMutationResult lib = await libService.CreateLibraryAsync(new("MigrateStd", null, true, [new(libRoot)], "Standard", "LocalStorage", "centralized"));

        // Seed 3 movies in centralized mode:
        // #1 coded multi-part ABC-101 with companion + managed subtitles, poster/fanart/preview/gif/wallcrop/nfo, plus rating & favorite
        // #2 & #3 uncoded collision ("clip.mp4" & "clip.mkv")
        string vCd1 = Path.Combine(libRoot, "ABC-101-CD1.mp4");
        string vCd2 = Path.Combine(libRoot, "ABC-101-CD2.mp4");
        string compSrt = Path.Combine(libRoot, "ABC-101-CD1.srt");
        string clip1 = Path.Combine(libRoot, "clip.mp4");
        string clip2 = Path.Combine(libRoot, "clip.mkv");
        await File.WriteAllBytesAsync(vCd1, [10, 20, 30]);
        await File.WriteAllBytesAsync(vCd2, [40, 50, 60]);
        await File.WriteAllTextAsync(compSrt, "1\n00:00:01,000 --> 00:00:02,000\nCompanion\n");
        await File.WriteAllBytesAsync(clip1, [1, 1, 1]);
        await File.WriteAllBytesAsync(clip2, [2, 2, 2]);

        string msMovieDir = Path.Combine(MediaStorageRoot, "ABC-101");
        string msSubDir = Path.Combine(msMovieDir, "subtitles");
        Directory.CreateDirectory(msSubDir);
        string msPoster = Path.Combine(msMovieDir, "ABC-101-poster.png");
        string msFanart = Path.Combine(msMovieDir, "ABC-101-fanart.png");
        string msPreview = Path.Combine(msMovieDir, "ABC-101-preview-01.png");
        string msGif = Path.Combine(msMovieDir, "ABC-101.gif");
        string msWall = Path.Combine(msMovieDir, "ABC-101-wallcrop.png");
        string msNfo = Path.Combine(msMovieDir, "ABC-101.nfo");
        string msManagedAss = Path.Combine(msSubDir, "ABC-101-CD1.ass");

        byte[] posterBytes = CreatePng(64, 96, SKColors.Coral);
        byte[] wallBytes = CreatePng(80, 60, SKColors.Gold);
        await File.WriteAllBytesAsync(msPoster, posterBytes);
        await File.WriteAllBytesAsync(msFanart, CreatePng(128, 72, SKColors.SkyBlue));
        await File.WriteAllBytesAsync(msPreview, CreatePng(96, 64, SKColors.LightGreen));
        await File.WriteAllBytesAsync(msGif, CreatePng(32, 32, SKColors.Silver));
        await File.WriteAllBytesAsync(msWall, wallBytes);
        await File.WriteAllTextAsync(msNfo, "<movie><title>ABC-101</title></movie>");
        await File.WriteAllTextAsync(msManagedAss, "[Events]\nDialogue: 0,0:00:01.00,0:00:02.00,Default,,0,0,0,,Managed\n");

        long m1, m2, m3;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            async Task<long> AddMovie(string code, string title, string? nfo = null)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = "INSERT INTO Movies(Code,Title,NfoPath,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES($c,$t,$n,1,'done',$at,$at,$at); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$c", code);
                cmd.Parameters.AddWithValue("$t", title);
                cmd.Parameters.AddWithValue("$n", (object?)nfo ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$at", now);
                return Convert.ToInt64(await cmd.ExecuteScalarAsync());
            }
            m1 = await AddMovie("ABC-101", "MultiPart Movie", msNfo);
            m2 = await AddMovie("", "clip");
            m3 = await AddMovie("", "clip");

            async Task AddFile(long mId, string path, bool primary)
            {
                await using var cmd = conn.CreateCommand();
                cmd.CommandText = """
                    INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                    VALUES($m,$lib,$p,lower($p),$n,$ext,3,'Video','Standard',$pri,'Present',$at,$at);
                    """;
                cmd.Parameters.AddWithValue("$m", mId);
                cmd.Parameters.AddWithValue("$lib", lib.Id);
                cmd.Parameters.AddWithValue("$p", path);
                cmd.Parameters.AddWithValue("$n", Path.GetFileName(path));
                cmd.Parameters.AddWithValue("$ext", Path.GetExtension(path));
                cmd.Parameters.AddWithValue("$pri", primary ? 1 : 0);
                cmd.Parameters.AddWithValue("$at", now);
                await cmd.ExecuteNonQueryAsync();
            }
            await AddFile(m1, vCd1, true);
            await AddFile(m1, vCd2, false);
            await AddFile(m2, clip1, true);
            await AddFile(m3, clip2, true);

            await using var exCmd = conn.CreateCommand();
            exCmd.CommandText = """
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m1,'Poster',$poster,1,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m1,'Fanart',$fanart,1,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m1,'Preview',$preview,0,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m1,'GIF',$gif,0,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m1,'GeneratedCard',$wall,1,0,'Provider',$at,$at);
                INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,CreatedAt,UpdatedAt) VALUES($m1,$nfo,'Provider',0,$at,$at);
                INSERT INTO UserMovieState(MovieId,IsFavorite,HasUserRating,UserRating,UpdatedAt) VALUES($m1,1,1,5,$at);
                """;
            exCmd.Parameters.AddWithValue("$m1", m1);
            exCmd.Parameters.AddWithValue("$poster", msPoster);
            exCmd.Parameters.AddWithValue("$fanart", msFanart);
            exCmd.Parameters.AddWithValue("$preview", msPreview);
            exCmd.Parameters.AddWithValue("$gif", msGif);
            exCmd.Parameters.AddWithValue("$wall", msWall);
            exCmd.Parameters.AddWithValue("$nfo", msNfo);
            exCmd.Parameters.AddWithValue("$at", now);
            await exCmd.ExecuteNonQueryAsync();
        }

        var migration = new StorageLayoutMigrationService(Database, resolver, new TaskLogService(Database));
        StorageLayoutMigrationPreviewDto preview = await migration.PreviewAsync(new(lib.Id, "per_movie_folder", true));
        Assert.Equal(3, preview.TotalMovies);
        Assert.Equal(3, preview.ActionableMovies);
        Assert.Equal(0, preview.ConflictMovies);
        Assert.Equal(4, preview.VideoMoves);

        StorageLayoutMigrationLaunchResult launch = await migration.ExecuteConfirmedAsync(new(lib.Id, "per_movie_folder", true, preview.ConfirmationToken));
        await migration.ExecuteTaskAsync(launch.TaskId, CancellationToken.None);

        string targetM1Dir = Path.Combine(libRoot, "ABC-101");
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.mp4")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD2.mp4")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.srt")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.ass")));
        Assert.Equal(posterBytes, await File.ReadAllBytesAsync(Path.Combine(targetM1Dir, "poster.png")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "fanart.png")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "extrafanart", "ABC-101-preview-01.png")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "extrafanart", "ABC-101.gif")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.nfo")));

        // Wallcrop MUST remain in MediaStorageRoot
        Assert.Equal(wallBytes, await File.ReadAllBytesAsync(msWall));

        // Uncoded collision resolution placed clip.mp4 and clip.mkv into distinct subdirs
        Assert.True(File.Exists(Path.Combine(libRoot, "clip", "clip.mp4")));
        Assert.True(File.Exists(Path.Combine(libRoot, $"clip-{m3}", "clip.mkv")));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            Assert.Equal("Completed", await TextAsync(conn, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}"));
            Assert.True(await ScalarAsync(conn, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='StorageLayoutMigration'") >= 3);
        }

        LibraryDto updatedLib = (await ProductReader.ReadLibrariesAsync(Database)).Single(l => l.Id == lib.Id);
        Assert.Equal("per_movie_folder", updatedLib.EffectiveStorageLayoutMode);

        // Rescan library: 0 duplicate movies, user favorite & rating preserved!
        ScanLaunchResult scan = await libService.StartScanAsync(lib.Id, new ScanLibraryCommand(FullScan: true, AutoSync: false));
        Assert.True(await libService.RunQueuedScanForTestsAsync(scan.TaskId));
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            Assert.Equal(3, await ScalarAsync(conn, "SELECT COUNT(*) FROM Movies"));
            Assert.Equal(1, await ScalarAsync(conn, $"SELECT IsFavorite FROM UserMovieState WHERE MovieId={m1}"));
            Assert.Equal(5, await ScalarAsync(conn, $"SELECT UserRating FROM UserMovieState WHERE MovieId={m1}"));
        }

        // Reverse migration back to centralized: images & NFO return to MediaStorageRoot while video & companion .srt stay intact!
        StorageLayoutMigrationPreviewDto revPreview = await migration.PreviewAsync(new(lib.Id, "centralized", false));
        Assert.True(revPreview.ActionableMovies >= 1);
        StorageLayoutMigrationLaunchResult revLaunch = await migration.ExecuteConfirmedAsync(new(lib.Id, "centralized", false, revPreview.ConfirmationToken));
        await migration.ExecuteTaskAsync(revLaunch.TaskId, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.mp4")));
        Assert.True(File.Exists(Path.Combine(targetM1Dir, "ABC-101-CD1.srt")));
        Assert.True(File.Exists(Path.Combine(MediaStorageRoot, "ABC-101", "poster.png")));
        Assert.True(File.Exists(Path.Combine(MediaStorageRoot, "ABC-101", "ABC-101-CD1.nfo")));
        Assert.Equal("centralized", (await ProductReader.ReadLibrariesAsync(Database)).Single(l => l.Id == lib.Id).EffectiveStorageLayoutMode);
    }

    [Fact]
    public async Task CentralizedLayoutNormalizesMediaResourcesWithoutMovingVideos()
    {
        var resolver = CreateResolver();
        var libService = CreateLibraryService();
        string libRoot = Path.Combine(root, "lib-central-normalize");
        Directory.CreateDirectory(libRoot);
        LibraryMutationResult lib = await libService.CreateLibraryAsync(new("CentralNormalize", null, true, [new(libRoot)], "Standard", "LocalStorage", "centralized"));

        string videoPath = Path.Combine(libRoot, "ABC-123-C.mp4");
        string companionSub = Path.Combine(libRoot, "ABC-123-C.srt");
        await File.WriteAllBytesAsync(videoPath, [7, 8, 9]);
        await File.WriteAllTextAsync(companionSub, "1\n00:00:01,000 --> 00:00:02,000\nCompanion\n");

        string movieDir = Path.Combine(MediaStorageRoot, "ABC-123");
        string legacySubDir = Path.Combine(movieDir, "subtitles");
        Directory.CreateDirectory(legacySubDir);
        string oldPoster = Path.Combine(movieDir, "ABC-123-poster.jpg");
        string oldPreview = Path.Combine(movieDir, "ABC-123-preview-01.jpg");
        string oldNfo = Path.Combine(movieDir, "ABC-123.nfo");
        string oldManagedSub = Path.Combine(legacySubDir, "ABC-123-C.zh.srt");
        byte[] posterBytes = CreatePng(40, 60, SKColors.Teal);
        byte[] previewBytes = CreatePng(64, 40, SKColors.SteelBlue);
        await File.WriteAllBytesAsync(oldPoster, posterBytes);
        await File.WriteAllBytesAsync(oldPreview, previewBytes);
        await File.WriteAllTextAsync(oldNfo, "<movie><title>ABC-123</title></movie>");
        await File.WriteAllTextAsync(oldManagedSub, "1\n00:00:01,000 --> 00:00:02,000\nManaged\n");

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Movies(Code,Title,NfoPath,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES('ABC-123','Normalize Me',$nfo,1,'done',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$nfo", oldNfo);
            cmd.Parameters.AddWithValue("$at", now);
            movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var assetCmd = conn.CreateCommand();
            assetCmd.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m,$lib,$video,lower($video),'ABC-123-C.mp4','.mp4',3,'Video','Standard',1,'Present',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m,'Poster',$poster,1,0,'Provider',$at,$at);
                INSERT INTO Images(MovieId,ImageType,FilePath,IsPrimary,IsLocked,Ownership,CreatedAt,UpdatedAt) VALUES($m,'Preview',$preview,0,0,'Provider',$at,$at);
                INSERT INTO NfoDocuments(MovieId,FilePath,Ownership,IsLocked,CreatedAt,UpdatedAt) VALUES($m,$nfo,'Provider',0,$at,$at);
                """;
            assetCmd.Parameters.AddWithValue("$m", movieId);
            assetCmd.Parameters.AddWithValue("$lib", lib.Id);
            assetCmd.Parameters.AddWithValue("$video", videoPath);
            assetCmd.Parameters.AddWithValue("$poster", oldPoster);
            assetCmd.Parameters.AddWithValue("$preview", oldPreview);
            assetCmd.Parameters.AddWithValue("$nfo", oldNfo);
            assetCmd.Parameters.AddWithValue("$at", now);
            await assetCmd.ExecuteNonQueryAsync();
        }

        var migration = new StorageLayoutMigrationService(Database, resolver, new TaskLogService(Database));
        StorageLayoutMigrationPreviewDto preview = await migration.PreviewAsync(new(lib.Id, "centralized", false));
        Assert.Equal(1, preview.ActionableMovies);
        Assert.Equal(0, preview.ConflictMovies);
        Assert.Equal(0, preview.VideoMoves);

        StorageLayoutMigrationLaunchResult launch = await migration.ExecuteConfirmedAsync(new(lib.Id, "centralized", false, preview.ConfirmationToken));
        await migration.ExecuteTaskAsync(launch.TaskId, CancellationToken.None);

        // 1. Original video and its companion subtitle stay exactly where they were.
        Assert.True(File.Exists(videoPath));
        Assert.True(File.Exists(companionSub));
        Assert.False(Directory.Exists(Path.Combine(libRoot, "ABC-123")));

        // 2. Resources are normalized to Emby names; legacy files and the empty subtitles/ dir are gone.
        string newPoster = Path.Combine(movieDir, "poster.jpg");
        string newPreview = Path.Combine(movieDir, "extrafanart", "ABC-123-preview-01.jpg");
        string newNfo = Path.Combine(movieDir, "ABC-123-C.nfo");
        string newManagedSub = Path.Combine(movieDir, "ABC-123-C.zh.srt");
        Assert.Equal(posterBytes, await File.ReadAllBytesAsync(newPoster));
        Assert.Equal(previewBytes, await File.ReadAllBytesAsync(newPreview));
        Assert.True(File.Exists(newNfo));
        Assert.True(File.Exists(newManagedSub));
        Assert.False(File.Exists(oldPoster));
        Assert.False(File.Exists(oldPreview));
        Assert.False(File.Exists(oldNfo));
        Assert.False(File.Exists(oldManagedSub));
        Assert.False(Directory.Exists(legacySubDir));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            Assert.Equal(videoPath, await TextAsync(conn, $"SELECT FilePath FROM MediaFiles WHERE MovieId={movieId}"));
            Assert.Equal(newPoster, await TextAsync(conn, $"SELECT FilePath FROM Images WHERE MovieId={movieId} AND ImageType='Poster'"));
            Assert.Equal(newPreview, await TextAsync(conn, $"SELECT FilePath FROM Images WHERE MovieId={movieId} AND ImageType='Preview'"));
            Assert.Equal(newNfo, await TextAsync(conn, $"SELECT NfoPath FROM Movies WHERE Id={movieId}"));
            Assert.Equal(newNfo, await TextAsync(conn, $"SELECT FilePath FROM NfoDocuments WHERE MovieId={movieId}"));
            Assert.Equal("Completed", await TextAsync(conn, $"SELECT Status FROM Tasks WHERE Id={launch.TaskId}"));
        }

        // 3. Running the same normalization again finds nothing to do.
        StorageLayoutMigrationPreviewDto again = await migration.PreviewAsync(new(lib.Id, "centralized", false));
        Assert.Equal(0, again.ActionableMovies);
    }

    [Fact]
    public async Task MigrationDetectsConflictsAndRejectsOfflineLibrary()
    {
        var resolver = CreateResolver();
        var libService = CreateLibraryService();
        string libRoot = Path.Combine(root, "lib-conflict");
        string occupiedDir = Path.Combine(libRoot, "CON-001");
        Directory.CreateDirectory(occupiedDir);

        LibraryMutationResult lib = await libService.CreateLibraryAsync(new("ConflictLib", null, true, [new(libRoot)], "Standard", "LocalStorage", "centralized"));
        string srcVideo = Path.Combine(libRoot, "CON-001.mp4");
        string existingTarget = Path.Combine(occupiedDir, "CON-001.mp4");
        await File.WriteAllBytesAsync(srcVideo, [1, 2, 3]);
        await File.WriteAllBytesAsync(existingTarget, [9, 9, 9]);

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Movies(Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt) VALUES('CON-001','Conflict Movie',0,'pending',$at,$at,$at);
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES(last_insert_rowid(),$lib,$vp,lower($vp),'CON-001.mp4','.mp4',3,'Video','Standard',1,'Present',$at,$at);
                """;
            cmd.Parameters.AddWithValue("$lib", lib.Id);
            cmd.Parameters.AddWithValue("$vp", srcVideo);
            cmd.Parameters.AddWithValue("$at", now);
            await cmd.ExecuteNonQueryAsync();
        }

        var migration = new StorageLayoutMigrationService(Database, resolver, new TaskLogService(Database));
        StorageLayoutMigrationPreviewDto preview = await migration.PreviewAsync(new(lib.Id, "per_movie_folder", true));
        Assert.Equal(1, preview.ConflictMovies);
        await Assert.ThrowsAsync<ArgumentException>(() =>
            migration.ExecuteConfirmedAsync(new(lib.Id, "per_movie_folder", true, preview.ConfirmationToken, SkipConflicts: false)));

        // Source and pre-existing destination remain untouched.
        Assert.True(File.Exists(srcVideo));
        Assert.Equal([9, 9, 9], await File.ReadAllBytesAsync(existingTarget));

        // Removing library directory simulates Offline library -> must throw InvalidOperationException
        Directory.Delete(libRoot, recursive: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            migration.PreviewAsync(new(lib.Id, "per_movie_folder", true)));
    }

    private sealed class StubSyncHttpClientFactory(Func<HttpRequestMessage, HttpResponseMessage> responder) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new Handler(responder), disposeHandler: true);

        private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
        {
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
                Task.FromResult(responder(request));
        }
    }

    private MetadataSyncExecutor CreateSyncExecutor(MediaStoragePathResolver resolver, IHttpClientFactory httpFactory)
    {
        var settings = new MetadataProviderSettingsService(Database);
        var metaTube = new MetaTubeProvider(httpFactory);
        var javBus = new JavBusProvider(httpFactory);
        var amane = new AmaneProvider(httpFactory);
        var extractor = new MovieNumberExtractor(FindMovieNumberRules());
        var composite = new CompositeMetadataProvider(amane, metaTube, javBus, extractor);
        var diagnostics = new ProviderDiagnosticsService(settings, metaTube, javBus, enableNetworkFiltering: false);
        return new MetadataSyncExecutor(
            Database,
            resolver,
            settings,
            diagnostics,
            composite,
            new MetadataWriteService(Database),
            new ImageDownloadService(httpFactory),
            new NfoService(Database, resolver),
            new TaskLogService(Database),
            movieNumberExtractor: extractor,
            autoSyncFailures: new MetadataAutoSyncFailureService(Database));
    }

    private async Task ConfigureMetaTubeOnlyForSyncAsync()
    {
        var settings = new MetadataProviderSettingsService(Database);
        await settings.SaveMetaTubeAsync(new(true, "http://127.0.0.1:8080/", 15, true, false, false, false));
        await settings.SaveJavBusAsync(new(false, 3, "https://www.javbus.com/", 15, 0, "", true, true, []));
        await using var conn = new SqliteConnection($"Data Source={Database}");
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();
        await MetadataProviderSettingsService.StoreAmaneAsync(conn, tx, SettingsDefaults.Amane with { Enabled = false });
        await MetadataProviderSettingsService.StoreNetworkAsync(conn, tx, ProviderNetworkSettingsDto.Default);
        await tx.CommitAsync();
        settings.InvalidateCache();
    }

    private async Task<string> WaitForSyncTerminalStatusAsync(MetadataSyncExecutor executor, long taskId)
    {
        await executor.StartAsync(CancellationToken.None);
        try
        {
            DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(12);
            while (DateTimeOffset.UtcNow < deadline)
            {
                await using var conn = new SqliteConnection($"Data Source={Database}");
                await conn.OpenAsync();
                string? status = await TextAsync(conn, $"SELECT Status FROM Tasks WHERE Id={taskId}");
                if (status is "Completed" or "CompletedWithErrors" or "CompletedWithWarnings" or "Failed" or "NoResult" or "Blocked" or "Cancelled")
                    return status;
                await Task.Delay(40);
            }
            throw new TimeoutException($"Sync task {taskId} did not finish in time.");
        }
        finally
        {
            await executor.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task SyncInPerMovieFolderModeAutoMovesLooseVideoAndWritesCanonicalAssetsDirectly()
    {
        await ConfigureMetaTubeOnlyForSyncAsync();
        var resolver = CreateResolver();
        var libService = CreateLibraryService();
        string libRoot = Path.Combine(root, "lib-auto-sync");
        Directory.CreateDirectory(libRoot);
        LibraryMutationResult lib = await libService.CreateLibraryAsync(new("AutoPerMovie", null, true, [new(libRoot)], "Standard", "LocalStorage", "per_movie_folder"));

        string looseVideo = Path.Combine(libRoot, "AUTO-001.mp4");
        string looseSub = Path.Combine(libRoot, "AUTO-001.zh.srt");
        await File.WriteAllBytesAsync(looseVideo, [1, 2, 3, 4]);
        await File.WriteAllTextAsync(looseSub, "1\n00:00:01,000 --> 00:00:02,000\nSub\n");

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Movies(Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES('AUTO-001','AUTO-001',0,'pending',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$at", now);
            movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var mfCmd = conn.CreateCommand();
            mfCmd.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m,$lib,$vp,lower($vp),'AUTO-001.mp4','.mp4',4,'Video','Standard',1,'Present',$at,$at);
                """;
            mfCmd.Parameters.AddWithValue("$m", movieId);
            mfCmd.Parameters.AddWithValue("$lib", lib.Id);
            mfCmd.Parameters.AddWithValue("$vp", looseVideo);
            mfCmd.Parameters.AddWithValue("$at", now);
            await mfCmd.ExecuteNonQueryAsync();
        }

        byte[] posterBytes = CreatePng(64, 96, SKColors.MediumBlue);
        byte[] fanartBytes = CreatePng(128, 72, SKColors.DarkSlateGray);
        var httpFactory = new StubSyncHttpClientFactory(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("/v1/movies/search", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"provider":"FANZA","id":"a1","number":"AUTO-001","title":"Auto Organized Title"}]}""", Encoding.UTF8, "application/json") };
            if (url.Contains("/v1/movies/FANZA/a1", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"provider":"FANZA","id":"a1","number":"AUTO-001","title":"Auto Organized Title","summary":"Synced Plot","runtime":90,"release_date":"2026-01-01","backdrop_url":"https://img.example/fanart.png","actors":["Actor Sync"],"genres":["Genre Sync"]}}""", Encoding.UTF8, "application/json") };
            if (url.Contains("/v1/images/primary/", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(posterBytes) { Headers = { ContentType = new("image/png") } } };
            if (url.Contains("fanart.png", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(fanartBytes) { Headers = { ContentType = new("image/png") } } };
            return new(HttpStatusCode.NotFound);
        });

        using MetadataSyncExecutor executor = CreateSyncExecutor(resolver, httpFactory);
        MetadataSyncLaunchResult launch = await executor.EnqueueAsync(movieId, "manual", overwrite: false);
        string status = await WaitForSyncTerminalStatusAsync(executor, launch.TaskId);
        Assert.Equal("Completed", status);

        string expectedDir = Path.Combine(libRoot, "AUTO-001");
        string expectedVideo = Path.Combine(expectedDir, "AUTO-001.mp4");
        string expectedSub = Path.Combine(expectedDir, "AUTO-001.zh.srt");
        string expectedNfo = Path.Combine(expectedDir, "AUTO-001.nfo");
        Assert.False(File.Exists(looseVideo));
        Assert.False(File.Exists(looseSub));
        Assert.Empty(Directory.EnumerateFiles(libRoot, "AUTO-001-*"));
        Assert.True(File.Exists(expectedVideo));
        Assert.True(File.Exists(expectedSub));
        Assert.True(File.Exists(Path.Combine(expectedDir, "poster.png")));
        Assert.True(File.Exists(Path.Combine(expectedDir, "fanart.png")));
        Assert.True(File.Exists(expectedNfo));

        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            Assert.Equal(expectedVideo, await TextAsync(conn, $"SELECT FilePath FROM MediaFiles WHERE MovieId={movieId}"));
            Assert.Equal(1, await ScalarAsync(conn, $"SELECT COUNT(*) FROM OperationAudit WHERE OperationType='AutoPerMovieFolder' AND EntityId={movieId}"));
        }
    }

    [Fact]
    public async Task SyncInCentralizedModeLeavesLooseVideoUntouched()
    {
        await ConfigureMetaTubeOnlyForSyncAsync();
        var resolver = CreateResolver();
        var libService = CreateLibraryService();
        string libRoot = Path.Combine(root, "lib-stay-sync");
        Directory.CreateDirectory(libRoot);
        LibraryMutationResult lib = await libService.CreateLibraryAsync(new("StayCentralized", null, true, [new(libRoot)], "Standard", "LocalStorage", "centralized"));

        string looseVideo = Path.Combine(libRoot, "STAY-001.mp4");
        await File.WriteAllBytesAsync(looseVideo, [5, 6, 7, 8]);

        long movieId;
        await using (var conn = new SqliteConnection($"Data Source={Database}"))
        {
            await conn.OpenAsync();
            const string now = "2026-12-09T10:00:00Z";
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO Movies(Code,Title,IsScraped,ScrapeStatus,CreatedAt,UpdatedAt,ImportedAt)
                VALUES('STAY-001','STAY-001',0,'pending',$at,$at,$at);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$at", now);
            movieId = Convert.ToInt64(await cmd.ExecuteScalarAsync());

            await using var mfCmd = conn.CreateCommand();
            mfCmd.CommandText = """
                INSERT INTO MediaFiles(MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt)
                VALUES($m,$lib,$vp,lower($vp),'STAY-001.mp4','.mp4',4,'Video','Standard',1,'Present',$at,$at);
                """;
            mfCmd.Parameters.AddWithValue("$m", movieId);
            mfCmd.Parameters.AddWithValue("$lib", lib.Id);
            mfCmd.Parameters.AddWithValue("$vp", looseVideo);
            mfCmd.Parameters.AddWithValue("$at", now);
            await mfCmd.ExecuteNonQueryAsync();
        }

        byte[] posterBytes = CreatePng(64, 96, SKColors.DarkOrange);
        byte[] fanartBytes = CreatePng(128, 72, SKColors.SteelBlue);
        var httpFactory = new StubSyncHttpClientFactory(request =>
        {
            string url = request.RequestUri!.AbsoluteUri;
            if (url.Contains("/v1/movies/search", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"provider":"FANZA","id":"s1","number":"STAY-001","title":"Centralized Stay Title"}]}""", Encoding.UTF8, "application/json") };
            if (url.Contains("/v1/movies/FANZA/s1", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new StringContent("""{"data":{"provider":"FANZA","id":"s1","number":"STAY-001","title":"Centralized Stay Title","summary":"Plot","runtime":90,"release_date":"2026-01-01","backdrop_url":"https://img.example/stay-fanart.png"}}""", Encoding.UTF8, "application/json") };
            if (url.Contains("/v1/images/primary/", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(posterBytes) { Headers = { ContentType = new("image/png") } } };
            if (url.Contains("stay-fanart.png", StringComparison.OrdinalIgnoreCase))
                return new(HttpStatusCode.OK) { Content = new ByteArrayContent(fanartBytes) { Headers = { ContentType = new("image/png") } } };
            return new(HttpStatusCode.NotFound);
        });

        using MetadataSyncExecutor executor = CreateSyncExecutor(resolver, httpFactory);
        MetadataSyncLaunchResult launch = await executor.EnqueueAsync(movieId, "manual", overwrite: false);
        string status = await WaitForSyncTerminalStatusAsync(executor, launch.TaskId);
        Assert.Equal("Completed", status);

        Assert.True(File.Exists(looseVideo));
        Assert.False(Directory.Exists(Path.Combine(libRoot, "STAY-001")));
        Assert.True(File.Exists(Path.Combine(MediaStorageRoot, "STAY-001", "poster.png")));
        Assert.True(File.Exists(Path.Combine(MediaStorageRoot, "STAY-001", "STAY-001.nfo")));
    }
}

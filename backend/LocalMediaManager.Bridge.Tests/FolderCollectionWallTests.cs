using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class FolderCollectionWallTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-folder-collection-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0014_ActorProfileFields.sql", "0015_LibraryTypesAndLocalMedia.sql", "0019_LibrarySourceAvailability.sql",
            "0020_MediaFileIdentity.sql", "0023_MovieGenreFilterIndex.sql", "0024_PersonalRecommendationDuplicateIndexes.sql",
            "0027_TaskHistoryDismissals.sql", "0031_MediaFilePartsAndFolderPaths.sql", "0042_FolderCollectionCovers.sql"
        })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }

        string at = "2026-11-28 00:00:00";
        await Execute(connection, """
            INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,SourceType,AvailabilityStatus,CreatedAt,UpdatedAt)
            VALUES
            (1,'标准库',1,0,'Standard',0,'LocalStorage','Online',$at,$at),
            (2,'合集目录库',1,1,'Local',1,'LocalStorage','Online',$at,$at)
            """, ("$at", at));

        await Execute(connection, """
            INSERT INTO Movies(Id,Code,Title,OriginalTitle,ReleaseDate,Description,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt,ImportedAt)
            VALUES
            (1,'SSIS-001','标准影片1','','2024-01-01','',0,1,'complete','Test',$at,$at,'2026-11-20 00:00:00'),
            (2,'SSIS-002','标准影片2','','2024-01-02','',0,1,'complete','Test',$at,$at,'2026-11-21 00:00:00'),
            (3,'','ep01','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-22 00:00:00'),
            (4,'','ep02','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-23 00:00:00'),
            (5,'','bonus01','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-24 00:00:00'),
            (6,'','clip01','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-25 00:00:00'),
            (7,'','clip02','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-26 00:00:00'),
            (8,'','loose-video','','','','0',0,'unscraped','Folder',$at,$at,'2026-11-27 00:00:00')
            """, ("$at", at));

        await Execute(connection, """
            INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,FolderRelativePath,DurationSeconds,CreatedAt,UpdatedAt)
            VALUES
            (1,1,1,'C:\std\SSIS-001.mp4','c:\std\ssis-001.mp4','SSIS-001.mp4',1000,'Video','LocalStorage',1,'Present',NULL,100,$at,$at),
            (2,2,1,'C:\std\SSIS-002.mp4','c:\std\ssis-002.mp4','SSIS-002.mp4',2000,'Video','LocalStorage',1,'Present',NULL,100,$at,$at),
            (3,3,2,'C:\col\黑椒盖饭\ep01.mp4','c:\col\黑椒盖饭\ep01.mp4','ep01.mp4',3000,'Video','LocalStorage',1,'Present','黑椒盖饭/ep01.mp4',100,$at,$at),
            (4,4,2,'C:\col\黑椒盖饭\ep02.mp4','c:\col\黑椒盖饭\ep02.mp4','ep02.mp4',4000,'Video','LocalStorage',1,'Present','黑椒盖饭/ep02.mp4',100,$at,$at),
            (5,5,2,'C:\col\黑椒盖饭\花絮\bonus01.mp4','c:\col\黑椒盖饭\花絮\bonus01.mp4','bonus01.mp4',5000,'Video','LocalStorage',1,'Present','黑椒盖饭/花絮/bonus01.mp4',100,$at,$at),
            (6,6,2,'C:\col\星野\clip01.mp4','c:\col\星野\clip01.mp4','clip01.mp4',1500,'Video','LocalStorage',1,'Present','星野/clip01.mp4',100,$at,$at),
            (7,7,2,'C:\col\星野\clip02.mp4','c:\col\星野\clip02.mp4','clip02.mp4',2500,'Video','LocalStorage',1,'Present','星野/clip02.mp4',100,$at,$at),
            (8,8,2,'C:\col\loose-video.mp4','c:\col\loose-video.mp4','loose-video.mp4',900,'Video','LocalStorage',1,'Present','loose-video.mp4',100,$at,$at)
            """, ("$at", at));

        // Give movie 4 (inside 黑椒盖饭) an image so it is chosen as the folder collection representative cover.
        await Execute(connection, """
            INSERT INTO Images(MovieId,ImageType,FilePath,CreatedAt,UpdatedAt)
            VALUES(4,'Screenshot','C:\cache\ep02-shot.jpg',$at,$at)
            """, ("$at", at));
        await Execute(connection, """
            INSERT INTO UserMovieState(MovieId,IsFavorite,UserRating,HasUserRating,PlayCount,UpdatedAt)
            VALUES(4,1,5,1,0,$at)
            """, ("$at", at));
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* isolated test cleanup */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task AdvancedSearchCollapsesFolderLibrariesOnlyWhenRequested()
    {
        MediaPageDto raw = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "", null, null, null, null, null, null,
            null, null, 0, "all", "all", "all", "all", null, "newest", 48, 0, collapseFolders: false);
        Assert.Equal(8, raw.Total);

        MediaPageDto collapsedAll = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "", null, null, null, null, null, null,
            null, null, 0, "all", "all", "all", "all", null, "newest", 48, 0, collapseFolders: true);
        Assert.Equal(5, collapsedAll.Total);
        Assert.Equal(5, collapsedAll.Items.Count);

        MediaCardDto collectionA = Assert.Single(collapsedAll.Items, item => item.IsFolderCollection && item.FolderPath == "黑椒盖饭");
        Assert.Equal(2, collectionA.FolderLibraryId);
        Assert.Equal(3, collectionA.FolderItemCount);
        Assert.Equal(1, collectionA.FolderSubfolderCount);
        Assert.Equal(12000, collectionA.FolderTotalBytes);
        Assert.Equal(4, collectionA.DataId); // Prefer representative movie with cover
        Assert.NotNull(collectionA.CoverUrl);
        Assert.Equal(5, collectionA.Grade);

        MediaCardDto collectionB = Assert.Single(collapsedAll.Items, item => item.IsFolderCollection && item.FolderPath == "星野");
        Assert.Equal(2, collectionB.FolderItemCount);
        Assert.Equal(0, collectionB.FolderSubfolderCount);

        Assert.Contains(collapsedAll.Items, item => !item.IsFolderCollection && item.Title == "loose-video");
        Assert.Contains(collapsedAll.Items, item => !item.IsFolderCollection && item.Code == "SSIS-001");

        // Filtering specifically to the folder library returns only 3 items (2 collections + 1 loose file)
        MediaPageDto collapsedLib = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "", null, null, null, null, null, null,
            null, null, 0, "all", "all", "all", "all", 2, "newest", 48, 0, collapseFolders: true);
        Assert.Equal(3, collapsedLib.Total);

        // Searching by collection folder name finds the collection card
        MediaPageDto keywordSearch = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "黑椒盖饭", null, null, null, null, null, null,
            null, null, 0, "all", "all", "all", "all", null, "newest", 48, 0, collapseFolders: true);
        Assert.Equal(1, keywordSearch.Total);
        Assert.Equal("黑椒盖饭", keywordSearch.Items[0].FolderPath);
    }

    [Fact]
    public async Task FolderCollectionDetailSupportsSubfoldersFiltersAndAllIds()
    {
        FolderCollectionDetailDto detail = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭");

        Assert.Equal(2, detail.LibraryId);
        Assert.Equal("合集目录库", detail.LibraryName);
        Assert.Equal("黑椒盖饭", detail.FolderPath);
        Assert.Equal("黑椒盖饭", detail.FolderName);
        Assert.Equal(3, detail.TotalItems);
        Assert.Equal(3, detail.MatchedItems);
        Assert.Equal(2, detail.DirectItemCount);
        Assert.Equal(12000, detail.TotalBytes);
        Assert.Equal(1, detail.RatedCount);
        Assert.Equal(4, detail.CoverMovieId);
        Assert.Single(detail.Subfolders);
        Assert.Equal("花絮", detail.Subfolders[0].Name);
        Assert.Equal("黑椒盖饭/花絮", detail.Subfolders[0].RelativePath);
        Assert.Equal(1, detail.Subfolders[0].ItemCount);

        FolderCollectionDetailDto directOnly = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭", subfolder: "__direct__");
        Assert.Equal(2, directOnly.MatchedItems);
        Assert.DoesNotContain(directOnly.Movies.Items, item => item.Title == "bonus01");

        FolderCollectionDetailDto subfolderFiltered = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭", subfolder: "黑椒盖饭/花絮");
        Assert.Equal(1, subfolderFiltered.MatchedItems);
        Assert.Equal("bonus01", subfolderFiltered.Movies.Items[0].Title);

        IReadOnlyList<long> ratedIds = await ProductReader.ReadFolderCollectionMovieIdsAsync(
            Database, 2, "黑椒盖饭", ratingFilter: "5");
        Assert.Equal([4], ratedIds);

        IReadOnlyList<long> allIds = await ProductReader.ReadFolderCollectionMovieIdsAsync(
            Database, 2, "黑椒盖饭");
        Assert.Equal(3, allIds.Count);
    }

    [Fact]
    public async Task FolderCollectionCustomCoverOverridesDefaultAndSafelyFallsBack()
    {
        var writer = new ProductWriter(Database);

        // Movie 5 belongs to 黑椒盖饭/花絮 inside library 2
        MutationResult setResult = await writer.SetFolderCollectionCoverAsync(2, "黑椒盖饭", 5);
        Assert.True(setResult.Changed);

        FolderCollectionDetailDto detail = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭");
        Assert.Equal(5, detail.CustomCoverMovieId);
        Assert.Equal(5, detail.CoverMovieId);

        MediaPageDto collapsed = await ProductReader.AdvancedSearchAsync(
            Database, "http://127.0.0.1:47831", "", null, null, null, null, null, null,
            null, null, 0, "all", "all", "all", "all", 2, "newest", 48, 0, collapseFolders: true);
        MediaCardDto collection = Assert.Single(collapsed.Items, item => item.IsFolderCollection && item.FolderPath == "黑椒盖饭");
        Assert.Equal(5, collection.DataId);

        // Movie 6 belongs to 星野, must be rejected for 黑椒盖饭
        await Assert.ThrowsAsync<ArgumentException>(() => writer.SetFolderCollectionCoverAsync(2, "黑椒盖饭", 6));

        // Simulate custom cover movie being deleted: cascade removes cover row and reader falls back to auto cover (movie 4)
        await using (var connection = new SqliteConnection($"Data Source={Database}")) {
            await connection.OpenAsync();
            await Execute(connection, "PRAGMA foreign_keys=ON; DELETE FROM Movies WHERE Id=5;");
        }
        SqliteConnection.ClearAllPools();

        FolderCollectionDetailDto afterDelete = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭");
        Assert.Null(afterDelete.CustomCoverMovieId);
        Assert.Equal(4, afterDelete.CoverMovieId);

        // Set movie 3 explicitly, then clear back to auto (movie 4)
        await writer.SetFolderCollectionCoverAsync(2, "黑椒盖饭", 3);
        await writer.ClearFolderCollectionCoverAsync(2, "黑椒盖饭");

        FolderCollectionDetailDto cleared = await ProductReader.ReadFolderCollectionDetailAsync(
            Database, "http://127.0.0.1:47831", 2, "黑椒盖饭");
        Assert.Null(cleared.CustomCoverMovieId);
        Assert.Equal(4, cleared.CoverMovieId);
    }

    private static async Task Execute(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync();
    }
}

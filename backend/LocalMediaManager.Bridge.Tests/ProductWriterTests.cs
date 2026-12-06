using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ProductWriterTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-writer-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private ProductWriter writer = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        writer = new ProductWriter(Database);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] { "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0014_ActorProfileFields.sql", "0029_CustomTagCategories.sql" }) {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
        await Execute(connection, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'TEST-001','Test',0,0,'unknown','Test','2026-01-01','2026-01-01'),(2,'TEST-002','Test 2',0,0,'unknown','Test','2026-01-01','2026-01-01')");
        await Execute(connection, "INSERT INTO MediaFiles(Id,MovieId,FilePath,NormalizedPath,FileName,FileSize,MediaType,SourceType,IsPrimary,ExistsState,DurationSeconds,CreatedAt,UpdatedAt) VALUES(1,1,'C:\\media\\TEST-001.mp4','c:\\media\\test-001.mp4','TEST-001.mp4',1,'Video','Local',1,'Present',0,'2026-01-01','2026-01-01'),(2,2,'D:\\copy\\TEST-001.mp4','d:\\copy\\test-001.mp4','TEST-001.mp4',1,'Video','Local',1,'Present',0,'2026-01-01','2026-01-01')");
        await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,LegacyId,CreatedAt,UpdatedAt) VALUES(1,'Actor A','actor a','Test',1,'2026-01-01','2026-01-01'),(2,'Actor B','actor b','Test',2,'2026-01-01','2026-01-01')");
    }

    [Fact]
    public async Task FavoriteAndRatingPersistAndClearWithoutConflatingZero()
    {
        await writer.SetUserStateAsync(1, new(null, 5));
        Assert.Equal((0L, 5d, 1L), await State(1));
        await writer.SetUserStateAsync(1, new(null, null, true));
        Assert.Equal((0L, 0d, 0L), await State(1));
        await using var connection = await Open();
        Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='UserState'"));
    }

    [Fact]
    public async Task PersonalRatingAcceptsOnlyWholeStarsFromOneToFive()
    {
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.SetUserStateAsync(1, new(null, 0)));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => writer.SetUserStateAsync(1, new(null, 2.5)));
        await writer.SetUserStateAsync(1, new(null, 3));
        Assert.Equal((0L, 3d, 1L), await State(1));
    }

    [Fact]
    public async Task PersonalRatingAndStarTagStayInSyncInOneTransaction()
    {
        await writer.SetUserStateAsync(1, new(null, 4));
        await using (var connection = await Open()) {
            Assert.Equal(1, await Scalar(connection, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name='四星'"));
        }
        var groups = new TagCatalogService(Database);
        var rating = (await groups.ReadGroupsAsync()).Single(group => group.Name == "评分");
        var one = rating.Tags.Single(tag => tag.Name == "一星");
        await writer.UpdateMovieTagsAsync(1, new([one.Id], []));
        Assert.Equal((0L, 1d, 1L), await State(1));
        await writer.SetRatingsAsync(new([1], null, true));
        await using var cleared = await Open();
        Assert.Equal(0, await Scalar(cleared, "SELECT COUNT(*) FROM MovieTags mt JOIN Tags t ON t.Id=mt.TagId WHERE mt.MovieId=1 AND t.Name IN ('五星','四星','三星','二星','一星')"));
    }

    [Fact]
    public async Task BatchRatingPersistsAndCanClearSelectedMovies()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => writer.SetRatingsAsync(new([1, 2], 4.5)));
        await writer.SetRatingsAsync(new([1, 2, 2], 5));
        Assert.Equal((0L, 5d, 1L), await State(1));
        Assert.Equal((0L, 5d, 1L), await State(2));

        await writer.SetRatingsAsync(new([1, 2], null, true));

        Assert.Equal((0L, 0d, 0L), await State(1));
        Assert.Equal((0L, 0d, 0L), await State(2));
        await using var connection = await Open();
        Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='BatchRating'"));
    }

    [Fact]
    public async Task TagsSupportCreateBindBatchAndConfirmedDelete()
    {
        var created = await writer.CreateTagAsync(new("My Tag", null, null));
        await writer.UpdateMovieTagsAsync(1, new([created.Id], []));
        await writer.UpdateBatchTagsAsync(new([1, 2], [created.Id], []));
        await using (var connection = await Open()) Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM MovieTags WHERE TagId=" + created.Id));
        var preview = await writer.PreviewDeleteTagAsync(created.Id);
        Assert.Equal(2, preview.AffectedMovies);
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.DeleteTagAsync(created.Id, new(preview.ConfirmationToken)));
        await writer.UpdateMovieTagsAsync(1, new([], [created.Id]));
        await writer.UpdateMovieTagsAsync(2, new([], [created.Id]));
        preview = await writer.PreviewDeleteTagAsync(created.Id);
        var deleted = await writer.DeleteTagAsync(created.Id, new(preview.ConfirmationToken));
        await using (var verify = await Open()) {
            Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tags WHERE Id=" + created.Id));
            Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='TagDelete'"));
        }
        await writer.RollbackAsync(deleted.AuditId);
        await using var restored = await Open();
        Assert.Equal(1, await Scalar(restored, "SELECT COUNT(*) FROM Tags WHERE Id=" + created.Id));
        Assert.Equal(0, await Scalar(restored, "SELECT COUNT(*) FROM MovieTags WHERE TagId=" + created.Id));
        Assert.Equal(1, await Scalar(restored, "SELECT COUNT(*) FROM OperationAudit WHERE OperationType='TagDelete' AND RevertedAt IS NOT NULL"));
    }

    [Fact]
    public async Task LegacyUserTagsCanBeEditedAndDeletedButRatingTagsStayProtected()
    {
        await using (var connection = await Open())
            await Execute(connection, "INSERT INTO Tags(Name,NormalizedName,Source,CategoryId,CreatedAt,UpdatedAt) VALUES('Legacy custom','legacy custom','LegacyLabel',(SELECT Id FROM TagCategories WHERE Name='其他'),'2026-01-01','2026-01-01')");

        long legacyTagId;
        long ratingTagId;
        await using (var connection = await Open())
        {
            legacyTagId = await Scalar(connection, "SELECT Id FROM Tags WHERE Name='Legacy custom'");
            ratingTagId = await Scalar(connection, "SELECT Id FROM Tags WHERE Name='五星'");
        }

        await writer.UpdateTagAsync(legacyTagId, new("Legacy renamed", null, null));
        await using (var connection = await Open())
            await Execute(connection, "INSERT INTO MovieTags(MovieId,TagId,CreatedAt) VALUES(1," + legacyTagId + ",'2026-01-01')");
        var preview = await writer.PreviewDeleteTagAsync(legacyTagId);
        Assert.Equal("Legacy renamed", preview.Name);
        Assert.Equal(1, preview.AffectedMovies);
        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.DeleteTagAsync(legacyTagId, new(preview.ConfirmationToken)));
        await using (var connection = await Open())
            Assert.Equal(1, await Scalar(connection, "SELECT COUNT(*) FROM MovieTags WHERE TagId=" + legacyTagId));

        await using (var connection = await Open())
            await Execute(connection, "DELETE FROM MovieTags WHERE TagId=" + legacyTagId);
        preview = await writer.PreviewDeleteTagAsync(legacyTagId);
        await writer.DeleteTagAsync(legacyTagId, new(preview.ConfirmationToken));

        await Assert.ThrowsAsync<InvalidOperationException>(() => writer.PreviewDeleteTagAsync(ratingTagId));
        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tags WHERE Id=" + legacyTagId));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Tags WHERE Id=" + ratingTagId));
    }

    [Fact]
    public async Task CustomTagMergePreservesAndDeduplicatesRelationsAndMovesTargetCategory()
    {
        var catalog = new TagCatalogService(Database);
        var groups = await catalog.ReadGroupsAsync();
        long originalCategory = groups.First(group => !group.IsSystem).Id;
        long destinationCategory = (await catalog.CreateCategoryAsync(new("Merge destination"))).Id;
        var first = await writer.CreateTagAsync(new("Merge source A", null, null, originalCategory));
        var second = await writer.CreateTagAsync(new("Merge source B", null, null, originalCategory));
        var target = await writer.CreateTagAsync(new("Merge target", null, null, originalCategory));
        await writer.UpdateMovieTagsAsync(1, new([first.Id, target.Id], []));
        await writer.UpdateMovieTagsAsync(2, new([second.Id], []));

        var merged = await catalog.MergeAsync(new([first.Id, second.Id], "Merge target", destinationCategory));

        Assert.Equal(target.Id, merged.TargetId);
        Assert.Equal(2, merged.MovieCount);
        await using var verify = await Open();
        Assert.Equal(destinationCategory, await Scalar(verify, $"SELECT CategoryId FROM Tags WHERE Id={target.Id}"));
        Assert.Equal(0, await Scalar(verify, $"SELECT COUNT(*) FROM Tags WHERE Id IN ({first.Id},{second.Id})"));
        Assert.Equal(2, await Scalar(verify, $"SELECT COUNT(*) FROM MovieTags WHERE TagId={target.Id}"));
        Assert.Equal(1, await Scalar(verify, $"SELECT COUNT(*) FROM MovieTags WHERE MovieId=1 AND TagId={target.Id}"));
    }

    [Fact]
    public async Task CustomTagMergeRejectsProtectedRatingTargetWithoutPartialChanges()
    {
        var catalog = new TagCatalogService(Database);
        var ratingCategory = (await catalog.ReadGroupsAsync()).Single(group => group.IsSystem);
        var first = await writer.CreateTagAsync(new("Protected merge source A", null, null));
        var second = await writer.CreateTagAsync(new("Protected merge source B", null, null));

        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.MergeAsync(new([first.Id, second.Id], "Protected merge result", ratingCategory.Id)));

        await using var verify = await Open();
        Assert.Equal(2, await Scalar(verify, $"SELECT COUNT(*) FROM Tags WHERE Id IN ({first.Id},{second.Id})"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Tags WHERE Name='Protected merge result'"));
    }

    [Fact]
    public async Task MovieTagRelationsHandleAddDuplicateRemoveMultipleAndNullCollections()
    {
        var first = await writer.CreateTagAsync(new("First Tag", null, null));
        var second = await writer.CreateTagAsync(new("Second Tag", null, null));

        await writer.UpdateMovieTagsAsync(1, new([first.Id], []));
        await writer.UpdateMovieTagsAsync(1, new([first.Id], []));
        await writer.UpdateMovieTagsAsync(1, new([second.Id], []));
        await using (var connection = await Open()) {
            Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM MovieTags WHERE MovieId=1"));
            Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM Tags WHERE Source='User' AND Name NOT IN ('五星','四星','三星','二星','一星')"));
        }

        await writer.UpdateMovieTagsAsync(1, new([], [first.Id]));
        await writer.UpdateMovieTagsAsync(1, new(null, null));
        await using (var connection = await Open()) {
            Assert.Equal(0, await Scalar(connection, $"SELECT COUNT(*) FROM MovieTags WHERE MovieId=1 AND TagId={first.Id}"));
            Assert.Equal(1, await Scalar(connection, $"SELECT COUNT(*) FROM MovieTags WHERE MovieId=1 AND TagId={second.Id}"));
        }

        await Assert.ThrowsAsync<KeyNotFoundException>(() => writer.UpdateMovieTagsAsync(9999, new([first.Id], [])));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => writer.UpdateMovieTagsAsync(1, new([9999], [])));
    }

    [Fact]
    public async Task ActorRelationsAndPlaybackHistoryAreTransactional()
    {
        await writer.SetMovieActorsAsync(1, new([1, 2, 2]));
        await writer.RecordPlaybackAsync(1, 1, "test-player", DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
        await writer.SavePlaybackPositionAsync(1, 123);
        await using var connection = await Open();
        Assert.Equal(2, await Scalar(connection, "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1"));
        Assert.Equal(1, await Scalar(connection, "SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(123, await Scalar(connection, "SELECT LastPositionSeconds FROM UserMovieState WHERE MovieId=1"));
        Assert.Equal(1, await Scalar(connection, "SELECT COUNT(*) FROM PlayHistory WHERE MovieId=1 AND Completed=1"));
    }

    [Fact]
    public async Task MovieDeleteRequiresPreviewDoesNotForceBackupAndDoesNotWriteDeletedRatingMemory()
    {
        await writer.SetUserStateAsync(1, new(null, 4));
        var preview = await writer.PreviewDeleteMovieAsync(1);
        Assert.False(preview.RatingWillBeRemembered);
        await writer.DeleteMovieAsync(1, new(preview.ConfirmationToken));
        await using var connection = await Open();
        Assert.Equal(0, await Scalar(connection, "SELECT COUNT(*) FROM Movies WHERE Id=1"));
        Assert.Equal(0, await Scalar(connection, "SELECT COUNT(*) FROM DeletedRatingMemory"));
        string operations = Path.Combine(root, "backups", "operations");
        Assert.False(Directory.Exists(operations) && Directory.GetFiles(operations, "movie-delete-*.db", SearchOption.AllDirectories).Length > 0);
    }

    [Fact]
    public async Task ActorIdZeroRepairUsesPreviewTaskAndDatabaseBackup()
    {
        await using (var connection = await Open()) {
            await Execute(connection, "INSERT INTO Actors(Id,Name,NormalizedName,LegacySource,LegacyId,CreatedAt,UpdatedAt) VALUES(0,'Actor A','actor a','Test',99,'2026-01-01','2026-01-01')");
            await Execute(connection, "INSERT INTO MovieActors(MovieId,ActorId,RoleName,SortOrder) VALUES(1,0,'',0)");
        }
        var preview = await writer.PreviewActorRepairAsync();
        Assert.Equal(1, preview.CandidateActors);
        Assert.Equal(1, preview.AffectedRelations);
        await writer.ApplyActorRepairAsync(new(preview.ConfirmationToken));
        await using var verify = await Open();
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM Actors WHERE Id=0"));
        Assert.Equal(0, await Scalar(verify, "SELECT COUNT(*) FROM MovieActors WHERE ActorId=0"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM MovieActors WHERE MovieId=1 AND ActorId=1"));
        Assert.Equal(1, await Scalar(verify, "SELECT COUNT(*) FROM Tasks WHERE TaskType='ActorRepair' AND Status='Completed'"));
        Assert.True(Directory.GetFiles(Path.Combine(root, "backups", "operations"), "actor-repair-*.db", SearchOption.AllDirectories).Length == 1);
    }

    [Fact]
    public async Task RecordPlaybackPrunesOldPlayHistoryAndClearPlaybackHistoryPreservesRatingsAndFavorites()
    {
        string oldStarted = DateTimeOffset.UtcNow.AddDays(-45).ToString("O");
        string oldEnded = DateTimeOffset.UtcNow.AddDays(-45).AddMinutes(2).ToString("O");
        await using (var db = await Open()) {
            await Execute(db, $"INSERT INTO PlayHistory(MovieId,MediaFileId,StartedAt,EndedAt,Completed,PlayerName) VALUES(1,1,'{oldStarted}','{oldEnded}',1,'old-player')");
        }
        await writer.SetUserStateAsync(1, new(true, 5));
        await writer.RecordPlaybackAsync(1, 1, "test-player", DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow);
        await writer.SavePlaybackPositionAsync(1, 90);

        await using (var afterRecord = await Open()) {
            Assert.Equal(1, await Scalar(afterRecord, "SELECT COUNT(*) FROM PlayHistory"));
            Assert.Equal(1, await Scalar(afterRecord, "SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
        }

        PlaybackHistoryClearResult cleared = await writer.ClearPlaybackHistoryAsync();
        Assert.Equal(1, cleared.ClearedMovies);
        Assert.Equal(1, cleared.ClearedHistoryRows);

        await using (var afterClear = await Open()) {
            Assert.Equal(0, await Scalar(afterClear, "SELECT COUNT(*) FROM PlayHistory"));
            Assert.Equal(0, await Scalar(afterClear, "SELECT PlayCount FROM UserMovieState WHERE MovieId=1"));
            Assert.Equal(0, await Scalar(afterClear, "SELECT LastPositionSeconds FROM UserMovieState WHERE MovieId=1"));
            var (favorite, rating, ratingSet) = await State(1);
            Assert.Equal((1, 5, 1), (favorite, rating, ratingSet));
            await using var cmd = afterClear.CreateCommand();
            cmd.CommandText = "SELECT LastPlayedAt IS NULL FROM UserMovieState WHERE MovieId=1";
            Assert.Equal(1L, Convert.ToInt64(await cmd.ExecuteScalarAsync()));
        }
    }

    [Fact]
    public async Task RenameKeptDuplicateUpdatesTitleAndDiskFileAndEnforcesSafetyGuards()
    {
        string freshRoot = Path.Combine(root, "kept-rename-db");
        await DatabaseUpgradeRunner.InitializeFreshAsync(freshRoot);
        string freshDb = Path.Combine(freshRoot, "data", "LocalMediaManager.db");
        var freshWriter = new ProductWriter(freshDb);

        string videoDir = Path.Combine(root, "kept-rename");
        Directory.CreateDirectory(videoDir);
        string srcPath = Path.Combine(videoDir, "OLD-KEEP.mp4");
        string clashPath = Path.Combine(videoDir, "TAKEN.mp4");
        await File.WriteAllBytesAsync(srcPath, [1, 2, 3]);
        await File.WriteAllBytesAsync(clashPath, [4, 5, 6]);

        await using (var db = new SqliteConnection($"Data Source={freshDb}")) {
            await db.OpenAsync();
            await Execute(db, "INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,IsReadOnlySidecar,CreatedAt,UpdatedAt) VALUES(10,'Writable',1,0,'Standard',0,0,'2026-01-01','2026-01-01'),(11,'ReadOnly',1,1,'Local',0,1,'2026-01-01','2026-01-01')");
            await Execute(db, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(1,'TEST-001','Test',0,0,'unknown','Test','2026-01-01','2026-01-01')");
            await using var cmd = db.CreateCommand();
            cmd.CommandText = "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(101,1,10,$p,$n,'OLD-KEEP.mp4','.mp4',3,'Video','Local',1,'Present','2026-01-01','2026-01-01')";
            cmd.Parameters.AddWithValue("$p", srcPath);
            cmd.Parameters.AddWithValue("$n", srcPath.ToLowerInvariant());
            await cmd.ExecuteNonQueryAsync();
        }

        // Extension change rejected
        await Assert.ThrowsAsync<ArgumentException>(() =>
            freshWriter.RenameKeptDuplicateAsync(new(1, 101, "Renamed Movie", "NEW-KEEP.mkv")));

        // Collision rejected
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            freshWriter.RenameKeptDuplicateAsync(new(1, 101, "Renamed Movie", "TAKEN")));

        // Valid rename updates DB title + disk file preserving .mp4
        RenameKeptDuplicateResultDto res = await freshWriter.RenameKeptDuplicateAsync(new(1, 101, "Renamed Movie Title", "NEW-KEEP"));
        Assert.True(res.Changed);
        Assert.Equal("Renamed Movie Title", res.Title);
        Assert.Equal("NEW-KEEP.mp4", res.FileName);
        Assert.False(File.Exists(srcPath));
        Assert.True(File.Exists(Path.Combine(videoDir, "NEW-KEEP.mp4")));

        await using (var verify = new SqliteConnection($"Data Source={freshDb}")) {
            await verify.OpenAsync();
            await using var c = verify.CreateCommand();
            c.CommandText = "SELECT Title FROM Movies WHERE Id=1";
            Assert.Equal("Renamed Movie Title", Convert.ToString(await c.ExecuteScalarAsync()));

            c.CommandText = "SELECT FileName FROM MediaFiles WHERE Id=101";
            Assert.Equal("NEW-KEEP.mp4", Convert.ToString(await c.ExecuteScalarAsync()));

            await Execute(verify, "UPDATE MediaFiles SET LibraryId=11 WHERE Id=101");
        }

        // Read-only library rejects file rename
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            freshWriter.RenameKeptDuplicateAsync(new(1, 101, null, "BLOCKED-NAME.mp4")));

        // Renaming only NewFileName auto-syncs unscraped title, while scraped movie preserves official title
        await using (var conn = new SqliteConnection($"Data Source={freshDb}")) {
            await conn.OpenAsync();
            await Execute(conn, "UPDATE MediaFiles SET LibraryId=10 WHERE Id=101");
            await Execute(conn, "INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt) VALUES(2,'SCRAPED-002','Official Scraped Title',0,1,'Complete','Test','2026-01-01','2026-01-01')");
            string p2 = Path.Combine(videoDir, "SCRAPED-OLD.mp4");
            await File.WriteAllBytesAsync(p2, [7, 8]);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,MediaType,SourceType,IsPrimary,ExistsState,CreatedAt,UpdatedAt) VALUES(102,2,10,$p,$n,'SCRAPED-OLD.mp4','.mp4',2,'Video','Local',1,'Present','2026-01-01','2026-01-01')";
            cmd.Parameters.AddWithValue("$p", p2);
            cmd.Parameters.AddWithValue("$n", p2.ToLowerInvariant());
            await cmd.ExecuteNonQueryAsync();
        }

        RenameKeptDuplicateResultDto unscrapedSync = await freshWriter.RenameKeptDuplicateAsync(new(1, 101, null, "AUTO-SYNCED-TITLE.mp4"));
        Assert.True(unscrapedSync.Changed);
        Assert.Equal("AUTO-SYNCED-TITLE", unscrapedSync.Title);
        Assert.Equal("AUTO-SYNCED-TITLE.mp4", unscrapedSync.FileName);

        RenameKeptDuplicateResultDto scrapedKeep = await freshWriter.RenameKeptDuplicateAsync(new(2, 102, null, "SCRAPED-RENAMED.mp4"));
        Assert.True(scrapedKeep.Changed);
        Assert.Equal("Official Scraped Title", scrapedKeep.Title);
        Assert.Equal("SCRAPED-RENAMED.mp4", scrapedKeep.FileName);
    }

    private async Task<(long Favorite, double Rating, long RatingSet)> State(long movieId)
    {
        await using var connection = await Open(); await using var command = connection.CreateCommand();
        command.CommandText = "SELECT IsFavorite,UserRating,HasUserRating FROM UserMovieState WHERE MovieId=$id"; command.Parameters.AddWithValue("$id", movieId);
        await using var reader = await command.ExecuteReaderAsync(); Assert.True(await reader.ReadAsync()); return (reader.GetInt64(0), reader.GetDouble(1), reader.GetInt64(2));
    }
    private async Task<SqliteConnection> Open() { var connection = new SqliteConnection($"Data Source={Database}"); await connection.OpenAsync(); return connection; }
    private static async Task<long> Scalar(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;return Convert.ToInt64(await command.ExecuteScalarAsync()); }
    private static async Task Execute(SqliteConnection connection, string sql) { await using var command=connection.CreateCommand();command.CommandText=sql;await command.ExecuteNonQueryAsync(); }
    public Task DisposeAsync() { SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } return Task.CompletedTask; }
}

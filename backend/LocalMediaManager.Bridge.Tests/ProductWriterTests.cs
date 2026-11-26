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

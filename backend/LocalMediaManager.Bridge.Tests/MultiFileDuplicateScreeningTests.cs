using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MultiFileDuplicateScreeningTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-multifile-dup-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "data", "LocalMediaManager.db");
    private string MediaRoot => Path.Combine(root, "media");

    private sealed class TestPermanentFiles : IPermanentFileDeletion
    {
        public Task<PermanentFileIdentity> InspectAsync(string path, long movieId, CancellationToken token)
        {
            if (!File.Exists(path)) return Task.FromResult(new PermanentFileIdentity("missing", 0));
            return Task.FromResult(new PermanentFileIdentity($"test:{movieId}:{Path.GetFileName(path)}", new FileInfo(path).Length));
        }

        public Task<IReadOnlyDictionary<string, (PermanentFileIdentity? Identity, Exception? Error)>> InspectBatchAsync(
            IReadOnlyList<(string Path, long MovieId)> files, CancellationToken token)
        {
            var map = new Dictionary<string, (PermanentFileIdentity?, Exception?)>(StringComparer.Ordinal);
            foreach (var (path, movieId) in files.DistinctBy(x => x.Path, StringComparer.Ordinal)) {
                map[path] = (File.Exists(path) ? new PermanentFileIdentity($"test:{movieId}:{Path.GetFileName(path)}", new FileInfo(path).Length) : new PermanentFileIdentity("missing", 0), null);
            }
            return Task.FromResult<IReadOnlyDictionary<string, (PermanentFileIdentity?, Exception?)>>(map);
        }

        public Task DeleteAsync(string path, string ticket, long taskId, long movieId, CancellationToken token)
        {
            if (File.Exists(path)) File.Delete(path);
            return Task.CompletedTask;
        }
    }

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(root);
        Directory.CreateDirectory(MediaRoot);
        await DatabaseUpgradeRunner.InitializeFreshAsync(root);
    }

    public async Task DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root)) {
            for (int i = 0; i < 5; i++) {
                try { Directory.Delete(root, recursive: true); break; }
                catch (IOException) when (i < 4) { await Task.Delay(50); }
            }
        }
    }

    [Fact]
    public async Task ScreensBucketsStrategiesClearsSuspectPartsAndSupportsBatchPreservePreview()
    {
        string p1 = Path.Combine(MediaRoot, "SAME-101-720p.mp4");
        string p2 = Path.Combine(MediaRoot, "SAME-101-1080p.mp4");
        string p3 = Path.Combine(MediaRoot, "MIX-202.mp4");
        string p4 = Path.Combine(MediaRoot, "MIX-202-UC.mp4");
        string p5 = Path.Combine(MediaRoot, "PART-303-cd1.mp4");
        string p6 = Path.Combine(MediaRoot, "PART-303-cd2.mp4");
        await File.WriteAllBytesAsync(p1, new byte[100]);
        await File.WriteAllBytesAsync(p2, new byte[400]);
        await File.WriteAllBytesAsync(p3, new byte[200]);
        await File.WriteAllBytesAsync(p4, new byte[300]);
        await File.WriteAllBytesAsync(p5, new byte[150]);
        await File.WriteAllBytesAsync(p6, new byte[180]);

        string tEarly = "2026-12-01T00:00:00Z";
        string tLate = "2026-12-02T00:00:00Z";
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecAsync(db, """
                INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,CreatedAt,UpdatedAt)
                VALUES(1,'Main',1,0,'Standard',0,$t1,$t1);
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(10,'SAME-101','Same Censored Dup',7200,1,'complete','Test',$t1,$t1),
                      (20,'MIX-202','Cross Edition',7200,1,'complete','Test',$t1,$t1),
                      (30,'PART-303','Valid Two Part',7200,1,'complete','Test',$t1,$t1);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,ResolutionWidth,ResolutionHeight,DurationSeconds,MediaType,SourceType,IsPrimary,PartIndex,Edition,ExistsState,CreatedAt,UpdatedAt)
                VALUES(101,10,1,$p1,$p1,'SAME-101-720p.mp4','.mp4',100,1280,720,3600,'Video','Local',1,NULL,'有码','Present',$t1,$t1),
                      (102,10,1,$p2,$p2,'SAME-101-1080p.mp4','.mp4',400,1920,1080,3605,'Video','Local',0,NULL,'有码','Present',$t2,$t2),
                      (201,20,1,$p3,$p3,'MIX-202.mp4','.mp4',200,1280,720,3600,'Video','Local',1,1,'有码','Present',$t1,$t1),
                      (202,20,1,$p4,$p4,'MIX-202-UC.mp4','.mp4',300,1920,1080,3600,'Video','Local',0,2,'无码','Present',$t2,$t2),
                      (301,30,1,$p5,$p5,'PART-303-cd1.mp4','.mp4',150,1280,720,3200,'Video','Local',1,1,'有码','Present',$t1,$t1),
                      (302,30,1,$p6,$p6,'PART-303-cd2.mp4','.mp4',180,1280,720,2400,'Video','Local',0,2,'有码','Present',$t2,$t2);
                """, ("$t1", tEarly), ("$t2", tLate), ("$p1", p1), ("$p2", p2), ("$p3", p3), ("$p4", p4), ("$p5", p5), ("$p6", p6));
        }

        // Default quality strategy + bucket=all: excludes clean normal_parts, highlights 1080p in same_edition_dup, highlights 无码 in cross_edition without auto-deleting it.
        MultiFileDuplicateResultsDto defaultRes = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "all", keepStrategy: "quality");
        Assert.Equal(3, defaultRes.TotalGroups);
        Assert.Equal(2, defaultRes.ActionableGroups);
        Assert.Equal(1, defaultRes.SameEditionGroups);
        Assert.Equal(1, defaultRes.CrossEditionGroups);
        Assert.Equal(1, defaultRes.SuspectPartGroups);
        Assert.Equal(1, defaultRes.NormalPartGroups);
        Assert.DoesNotContain(defaultRes.Groups, g => g.MovieId == 30);

        MultiFileDuplicateGroupDto sameGroup = Assert.Single(defaultRes.Groups, g => g.MovieId == 10);
        Assert.Equal("same_edition_dup", sameGroup.Bucket);
        Assert.Equal(102, sameGroup.RecommendedKeepFileId);
        Assert.True(sameGroup.Files.Single(f => f.MediaFileId == 101).AutoSelectForDelete);
        Assert.False(sameGroup.Files.Single(f => f.MediaFileId == 102).AutoSelectForDelete);

        MultiFileDuplicateGroupDto crossGroup = Assert.Single(defaultRes.Groups, g => g.MovieId == 20);
        Assert.Equal("cross_edition", crossGroup.Bucket);
        Assert.True(crossGroup.HasSuspectPart);
        Assert.Equal(202, crossGroup.RecommendedKeepFileId);
        Assert.All(crossGroup.Files, f => Assert.False(f.AutoSelectForDelete));

        // Switch strategy to earliest: 101 becomes recommended keep for SAME-101.
        MultiFileDuplicateResultsDto earliestRes = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "same_edition_dup", keepStrategy: "earliest");
        Assert.Equal(101, Assert.Single(earliestRes.Groups).RecommendedKeepFileId);

        // Clear suspect PartIndex on Movie 20 (DB only, disk untouched).
        var writer = new ProductWriter(Database);
        ProductWriter.ClearSuspectPartIndexResult clearRes = await writer.ClearSuspectPartIndexAsync(new([20]));
        Assert.Equal(2, clearRes.ClearedFiles);
        Assert.Equal(1, clearRes.AffectedMovies);
        Assert.True(File.Exists(p3));
        Assert.True(File.Exists(p4));

        MultiFileDuplicateResultsDto afterClear = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "suspect_part");
        Assert.Equal(0, afterClear.SuspectPartGroups);

        // SafeDelete batch preview with PreserveMovies=true across 2 movies (deleting 1 file per movie).
        var safeDelete = new SafeDeleteWorkflowService(Database, writer, new TaskLogService(Database), permanentFiles: new TestPermanentFiles());
        SafeDeletePreview batchPreview = await safeDelete.PreviewAsync(new([10, 20], "permanent", DeleteDatabaseInfo: true, PreserveMovies: true, MediaFileIds: [101, 201]));
        Assert.Equal(2, batchPreview.MovieCount);
        Assert.All(batchPreview.Items, item => Assert.Single(item.Files));

        // Guard rejects deleting ALL video files of a movie.
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            safeDelete.PreviewAsync(new([10], "permanent", DeleteDatabaseInfo: true, PreserveMovies: true, MediaFileIds: [101, 102])));
    }

    [Fact]
    public async Task RecognizesCodeAttachedPartsAndTotalDurationSplitsWithoutFalseDuplicate()
    {
        string fc1 = Path.Combine(MediaRoot, "FC2-PPV-9001234-1+无码.mp4");
        string fc2 = Path.Combine(MediaRoot, "FC2-PPV-9001234-2+无码.mp4");
        string dvd1 = Path.Combine(MediaRoot, "DVD-505-cd1.mp4");
        string dvd2 = Path.Combine(MediaRoot, "DVD-505-cd2.mp4");
        string dup1 = Path.Combine(MediaRoot, "DUP-404+标题-part1.mp4");
        string dup2 = Path.Combine(MediaRoot, "DUP-404+标题-part2.mp4");
        foreach (string f in new[] { fc1, fc2, dvd1, dvd2, dup1, dup2 })
            await File.WriteAllBytesAsync(f, new byte[128]);

        string t1 = "2026-12-01T00:00:00Z";
        string t2 = "2026-12-01T01:00:00Z";
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecAsync(db, """
                INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,CreatedAt,UpdatedAt)
                VALUES(1,'Main',1,0,'Standard',0,$t1,$t1);
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(40,'FC2-PPV-9001234','FC2 Two Part',3750,1,'complete','Test',$t1,$t1),
                      (50,'DVD-505','Balanced Two Part',7200,1,'complete','Test',$t1,$t1),
                      (60,'DUP-404','False Part Full Length',7200,1,'complete','Test',$t1,$t1);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,ResolutionWidth,ResolutionHeight,DurationSeconds,MediaType,SourceType,IsPrimary,PartIndex,Edition,ExistsState,CreatedAt,UpdatedAt)
                VALUES(401,40,1,$fc1,$fc1,'FC2-PPV-9001234-1+无码.mp4','.mp4',128,1920,1080,1800,'Video','Local',1,NULL,'无码','Present',$t1,$t1),
                      (402,40,1,$fc2,$fc2,'FC2-PPV-9001234-2+无码.mp4','.mp4',128,1920,1080,1950,'Video','Local',0,NULL,'无码','Present',$t2,$t2),
                      (501,50,1,$d1,$d1,'DVD-505-cd1.mp4','.mp4',128,1920,1080,3605,'Video','Local',1,1,'有码','Present',$t1,$t1),
                      (502,50,1,$d2,$d2,'DVD-505-cd2.mp4','.mp4',128,1920,1080,3595,'Video','Local',0,2,'有码','Present',$t2,$t2),
                      (601,60,1,$u1,$u1,'DUP-404+标题-part1.mp4','.mp4',128,1920,1080,7198,'Video','Local',1,1,'有码','Present',$t1,$t1),
                      (602,60,1,$u2,$u2,'DUP-404+标题-part2.mp4','.mp4',128,1920,1080,7202,'Video','Local',0,2,'有码','Present',$t2,$t2);
                """,
                ("$t1", t1), ("$t2", t2),
                ("$fc1", fc1), ("$fc2", fc2),
                ("$d1", dvd1), ("$d2", dvd2),
                ("$u1", dup1), ("$u2", dup2));
        }

        MultiFileDuplicateResultsDto allNormal = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "normal_parts");
        Assert.Contains(allNormal.Groups, g => g.MovieId == 40 && !g.HasSuspectPart);
        Assert.Contains(allNormal.Groups, g => g.MovieId == 50 && !g.HasSuspectPart);
        Assert.DoesNotContain(allNormal.Groups, g => g.MovieId == 60);

        MultiFileDuplicateResultsDto anomalies = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "all");
        MultiFileDuplicateGroupDto dupGroup = Assert.Single(anomalies.Groups, g => g.MovieId == 60);
        Assert.Equal("same_edition_dup", dupGroup.Bucket);
        Assert.True(dupGroup.HasSuspectPart);
    }

    [Fact]
    public async Task ThreeFileSameEditionClustersDuplicatePairAndPreservesDistinctShortClip()
    {
        string f1 = Path.Combine(MediaRoot, "FC2-PPV-1288053.mp4");
        string f2 = Path.Combine(MediaRoot, "FC2-PPV-1288053(1).mp4");
        string f3 = Path.Combine(MediaRoot, "FC2-PPV-1288053part3.mp4");
        foreach (string f in new[] { f1, f2, f3 })
            await File.WriteAllBytesAsync(f, new byte[128]);

        string t1 = "2026-12-01T00:00:00Z";
        string t2 = "2026-12-01T01:00:00Z";
        string t3 = "2026-12-01T02:00:00Z";
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecAsync(db, """
                INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,CreatedAt,UpdatedAt)
                VALUES(1,'Main',1,0,'Standard',0,$t1,$t1);
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(70,'FC2-PPV-1288053','Three Files Mixed',2810,1,'complete','Test',$t1,$t1);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,ResolutionWidth,ResolutionHeight,DurationSeconds,MediaType,SourceType,IsPrimary,PartIndex,Edition,ExistsState,CreatedAt,UpdatedAt)
                VALUES(701,70,1,$f1,$f1,'FC2-PPV-1288053.mp4','.mp4',500,1920,1080,2391,'Video','Local',1,NULL,'无码','Present',$t1,$t1),
                      (702,70,1,$f2,$f2,'FC2-PPV-1288053(1).mp4','.mp4',300,1280,720,2391,'Video','Local',0,NULL,'无码','Present',$t2,$t2),
                      (703,70,1,$f3,$f3,'FC2-PPV-1288053part3.mp4','.mp4',120,1920,1080,419,'Video','Local',0,3,'无码','Present',$t3,$t3);
                """, ("$t1", t1), ("$t2", t2), ("$t3", t3), ("$f1", f1), ("$f2", f2), ("$f3", f3));
        }

        MultiFileDuplicateResultsDto res = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "same_edition_dup");
        MultiFileDuplicateGroupDto group = Assert.Single(res.Groups, g => g.MovieId == 70);
        var mainKeep = Assert.Single(group.Files, f => f.MediaFileId == 701);
        var dupCopy = Assert.Single(group.Files, f => f.MediaFileId == 702);
        var shortPart = Assert.Single(group.Files, f => f.MediaFileId == 703);

        Assert.Equal(mainKeep.ClusterId, dupCopy.ClusterId);
        Assert.NotEqual(mainKeep.ClusterId, shortPart.ClusterId);
        Assert.False(mainKeep.AutoSelectForDelete);
        Assert.True(dupCopy.AutoSelectForDelete);
        Assert.True(shortPart.IsDistinctClip);
        Assert.False(shortPart.AutoSelectForDelete);
    }

    [Fact]
    public async Task ImplicitPartOneNullAndPartTwoWithDifferentDurationsIsNotFlagged()
    {
        string f1 = Path.Combine(MediaRoot, "FC2-PPV-1837748.mp4");
        string f2 = Path.Combine(MediaRoot, "FC2-PPV-1837748_2.mp4");
        string f82a = Path.Combine(MediaRoot, "FC2-PPV-1837750.mp4");
        string f82b = Path.Combine(MediaRoot, "FC2-PPV-1837750-1.mp4");
        string f82c = Path.Combine(MediaRoot, "FC2-PPV-1837750-2.mp4");
        foreach (string p in new[] { f1, f2, f82a, f82b, f82c })
            await File.WriteAllBytesAsync(p, new byte[128]);

        string now = "2026-12-02T00:00:00Z";
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecAsync(db, """
                INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,CreatedAt,UpdatedAt)
                VALUES(1,'Main',1,0,'Standard',0,$now,$now);
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(80,'FC2-PPV-1837748','Implicit Part 1 & 2',2600,1,'complete','Test',$now,$now),
                      (81,'FC2-PPV-1837749','Near Duplicate Duration',2400,1,'complete','Test',$now,$now),
                      (82,'FC2-PPV-1837750','Explicit Part 1 Conflict',2600,1,'complete','Test',$now,$now);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,ResolutionWidth,ResolutionHeight,DurationSeconds,MediaType,SourceType,IsPrimary,PartIndex,Edition,ExistsState,CreatedAt,UpdatedAt)
                VALUES(801,80,1,$f1,$f1,'FC2-PPV-1837748.mp4','.mp4',500,1920,1080,1500,'Video','Local',1,NULL,'无码','Present',$now,$now),
                      (802,80,1,$f2,$f2,'FC2-PPV-1837748_2.mp4','.mp4',400,1920,1080,1100,'Video','Local',0,2,'无码','Present',$now,$now),
                      (811,81,1,$f1,$f1,'FC2-PPV-1837749.mp4','.mp4',500,1920,1080,2400,'Video','Local',1,NULL,'无码','Present',$now,$now),
                      (812,81,1,$f2,$f2,'FC2-PPV-1837749_2.mp4','.mp4',400,1920,1080,2398,'Video','Local',0,2,'无码','Present',$now,$now),
                      (821,82,1,$f82a,$f82a,'FC2-PPV-1837750.mp4','.mp4',500,1920,1080,1500,'Video','Local',1,NULL,'无码','Present',$now,$now),
                      (822,82,1,$f82b,$f82b,'FC2-PPV-1837750-1.mp4','.mp4',400,1920,1080,1100,'Video','Local',0,1,'无码','Present',$now,$now),
                      (823,82,1,$f82c,$f82c,'FC2-PPV-1837750-2.mp4','.mp4',400,1920,1080,900,'Video','Local',0,2,'无码','Present',$now,$now);
                """, ("$now", now), ("$f1", f1), ("$f2", f2), ("$f82a", f82a), ("$f82b", f82b), ("$f82c", f82c));
        }

        MultiFileDuplicateResultsDto res = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "all");
        Assert.Equal(3, res.TotalGroups);
        Assert.Equal(2, res.ActionableGroups);
        Assert.DoesNotContain(res.Groups, g => g.MovieId == 80);
        Assert.Contains(res.Groups, g => g.MovieId == 81);
        Assert.Contains(res.Groups, g => g.MovieId == 82);
    }

    [Fact]
    public async Task TrailingSliceSuffixesAndTwoFileFc2ZeroBasedPartsAreNotFalseDuplicates()
    {
        string md1 = Path.Combine(MediaRoot, "MD-0370-1 示例上集_v1.mp4");
        string md2 = Path.Combine(MediaRoot, "MD-0370-1 示例上集_v2.mp4");
        string md3 = Path.Combine(MediaRoot, "MD-0370-1 示例上集_v3.mp4");
        string md4 = Path.Combine(MediaRoot, "MD-0370-1 示例上集_v4.mp4");
        string fcMain = Path.Combine(MediaRoot, "FC2-PPV-2688040.mp4");
        string fcSub = Path.Combine(MediaRoot, "FC2-PPV-2688040_1.mp4");
        foreach (string p in new[] { md1, md2, md3, md4, fcMain, fcSub })
            await File.WriteAllBytesAsync(p, new byte[128]);

        string now = "2026-12-23T00:00:00Z";
        await using (var db = new SqliteConnection($"Data Source={Database}")) {
            await db.OpenAsync();
            await ExecAsync(db, """
                INSERT INTO Libraries(Id,Name,IsEnabled,SortOrder,LibraryType,IsFolder,CreatedAt,UpdatedAt)
                VALUES(1,'Main',1,0,'Standard',0,$now,$now);
                INSERT INTO Movies(Id,Code,Title,DurationSeconds,IsScraped,ScrapeStatus,LegacySource,CreatedAt,UpdatedAt)
                VALUES(90,'MD-0370','MD-0370-1 Four Slices',1372,1,'complete','Test',$now,$now),
                      (91,'FC2-PPV-2688040','FC2 Main + _1 Bonus',0,1,'complete','Test',$now,$now);
                INSERT INTO MediaFiles(Id,MovieId,LibraryId,FilePath,NormalizedPath,FileName,Extension,FileSize,ResolutionWidth,ResolutionHeight,DurationSeconds,MediaType,SourceType,IsPrimary,PartIndex,Edition,ExistsState,CreatedAt,UpdatedAt)
                VALUES(901,90,1,$md1,$md1,'MD-0370-1 示例上集_v1.mp4','.mp4',500,1920,1080,343,'Video','Local',1,1,'','Present',$now,$now),
                      (902,90,1,$md2,$md2,'MD-0370-1 示例上集_v2.mp4','.mp4',480,1920,1080,343,'Video','Local',0,1,'','Present',$now,$now),
                      (903,90,1,$md3,$md3,'MD-0370-1 示例上集_v3.mp4','.mp4',510,1920,1080,343,'Video','Local',0,1,'','Present',$now,$now),
                      (904,90,1,$md4,$md4,'MD-0370-1 示例上集_v4.mp4','.mp4',490,1920,1080,343,'Video','Local',0,1,'','Present',$now,$now),
                      (911,91,1,$fcMain,$fcMain,'FC2-PPV-2688040.mp4','.mp4',800,1920,1080,0,'Video','Local',1,NULL,'无码','Present',$now,$now),
                      (912,91,1,$fcSub,$fcSub,'FC2-PPV-2688040_1.mp4','.mp4',300,1920,1080,0,'Video','Local',0,1,'无码','Present',$now,$now);
                """, ("$now", now), ("$md1", md1), ("$md2", md2), ("$md3", md3), ("$md4", md4), ("$fcMain", fcMain), ("$fcSub", fcSub));
        }

        MultiFileDuplicateResultsDto anomalies = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "all");
        Assert.DoesNotContain(anomalies.Groups, g => g.MovieId == 90);
        Assert.DoesNotContain(anomalies.Groups, g => g.MovieId == 91);

        MultiFileDuplicateResultsDto normal = await ProductReader.ReadMultiFileDuplicatesAsync(Database, bucket: "normal_parts");
        var mdGroup = Assert.Single(normal.Groups, g => g.MovieId == 90);
        Assert.False(mdGroup.HasSuspectPart);
        Assert.All(mdGroup.Files, f => Assert.False(f.AutoSelectForDelete));

        var fcGroup = Assert.Single(normal.Groups, g => g.MovieId == 91);
        Assert.False(fcGroup.HasSuspectPart);
        Assert.All(fcGroup.Files, f => Assert.False(f.AutoSelectForDelete));
    }

    private static async Task ExecAsync(SqliteConnection db, string sql, params (string Name, object? Value)[] parameters)
    {
        await using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        await cmd.ExecuteNonQueryAsync();
    }
}

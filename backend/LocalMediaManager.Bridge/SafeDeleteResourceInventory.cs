using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed partial class SafeDeleteWorkflowService
{
    // Called in the final short SQL transaction BEFORE the movie cascade. No
    // filesystem calls: preserve authoritative resource provenance for scanning.
    private static async Task RetainMovieResourcesAsync(SqliteConnection db, SqliteTransaction tx,
        long taskId, SafeDeleteMoviePreview item, CancellationToken token)
    {
        foreach (var source in new[] {
            ("Images", "FilePath", "ImageType", "FileHash", "COALESCE(FileSize,0)"),
            ("NfoDocuments", "FilePath", "'NFO'", "FileHash", "0"),
            ("ImageCacheEntries", "CachePath", "'Thumbnail'", "FileHash", "COALESCE(FileSize,0)"),
            ("Movies", "NfoPath", "'NFO'", "NULL", "0"),
            ("MediaFiles", "FilePath", "MediaType", "FileHash", "COALESCE(FileSize,0)") }) {
            await using var read = db.CreateCommand(); read.Transaction = tx;
            string owner = source.Item1 == "Movies" ? "Id" : "MovieId";
            string filter = source.Item1 == "MediaFiles" ? " AND MediaType<>'Video'" : "";
            read.CommandText = $"SELECT {source.Item2},{source.Item3},{source.Item4},{source.Item5} FROM {source.Item1} WHERE {owner}=$movie AND {source.Item2} IS NOT NULL AND {source.Item2}<>''{filter}";
            read.Parameters.AddWithValue("$movie", item.MovieId);
            var resources = new List<(string Path,string Kind,string? Hash,long Bytes)>();
            await using (var rows = await read.ExecuteReaderAsync(token))
                while(await rows.ReadAsync(token)) resources.Add((rows.GetString(0), rows.GetString(1), rows.IsDBNull(2) ? null : rows.GetString(2), rows.GetInt64(3)));
            if (resources.Count == 0) continue;
            // Reuse one prepared statement per source table instead of creating
            // a command for every retained image/cache row.
            await using var save = db.CreateCommand(); save.Transaction = tx;
            save.CommandText = """
                INSERT INTO RetainedResources(OriginalMovieId,SourceTaskId,Kind,Path,PathKey,ExpectedHash,Size,UpdatedAt)
                VALUES($movie,$task,$kind,$path,$key,$hash,$size,$at)
                ON CONFLICT(PathKey) DO UPDATE SET OriginalMovieId=excluded.OriginalMovieId,SourceTaskId=excluded.SourceTaskId,
                  ExpectedHash=COALESCE(NULLIF(excluded.ExpectedHash,''),RetainedResources.ExpectedHash),
                  Classification='PendingScan',ScanTaskId=NULL,UpdatedAt=excluded.UpdatedAt
                """;
            var pMovie = save.Parameters.Add("$movie", SqliteType.Integer);
            var pTask = save.Parameters.Add("$task", SqliteType.Integer);
            var pKind = save.Parameters.Add("$kind", SqliteType.Text);
            var pPath = save.Parameters.Add("$path", SqliteType.Text);
            var pKey = save.Parameters.Add("$key", SqliteType.Text);
            var pHash = save.Parameters.Add("$hash", SqliteType.Text);
            var pSize = save.Parameters.Add("$size", SqliteType.Integer);
            var pAt = save.Parameters.Add("$at", SqliteType.Text);
            pMovie.Value = item.MovieId; pTask.Value = taskId; pAt.Value = Now();
            foreach (var resource in resources) {
                pKind.Value = resource.Kind; pPath.Value = resource.Path;
                pKey.Value = ReferenceKey(resource.Path);
                pHash.Value = (object?)resource.Hash ?? DBNull.Value;
                pSize.Value = resource.Bytes;
                await save.ExecuteNonQueryAsync(token);
            }
        }
        await using var metadata = db.CreateCommand(); metadata.Transaction = tx;
        metadata.CommandText = """
            INSERT INTO RetainedResources(OriginalMovieId,SourceTaskId,Kind,PathKey,MetadataJson,UpdatedAt)
            SELECT Id,$task,'Metadata','metadata:'||Id,
              json_object('code',Code,'title',Title,'originalTitle',OriginalTitle,'description',Description,
                          'releaseDate',ReleaseDate,'durationSeconds',DurationSeconds,'providerRating',ProviderRating,
                          'actors',(SELECT json_group_array(ActorId) FROM MovieActors WHERE MovieId=Movies.Id),
                          'tags',(SELECT json_group_array(TagId) FROM MovieTags WHERE MovieId=Movies.Id)),$at
            FROM Movies WHERE Id=$movie
            ON CONFLICT(PathKey) DO UPDATE SET MetadataJson=excluded.MetadataJson,SourceTaskId=excluded.SourceTaskId,
              Classification='PendingScan',ScanTaskId=NULL,UpdatedAt=excluded.UpdatedAt
            """;
        metadata.Parameters.AddWithValue("$movie",item.MovieId); metadata.Parameters.AddWithValue("$task",taskId); metadata.Parameters.AddWithValue("$at",Now());
        await metadata.ExecuteNonQueryAsync(token);
    }
}

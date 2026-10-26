using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class MediaFilePartsMigrationTests
{
    [Fact]
    public async Task MigrationAddsFolderAndPartColumnsWithoutChangingExistingRows()
    {
        string database = Path.Combine(Path.GetTempPath(), $"lmm-parts-{Guid.NewGuid():N}.db");
        try {
            await using var connection = new SqliteConnection($"Data Source={database}");
            await connection.OpenAsync();
            await ExecuteAsync(connection, await ReadMigrationAsync("0001_InitialSchema.sql"));
            await ExecuteAsync(connection, "INSERT INTO Libraries(Name,CreatedAt,UpdatedAt) VALUES('Folder', 'now', 'now'); INSERT INTO Movies(Code,Title,CreatedAt,UpdatedAt) VALUES('FC2-PPV-1234567','test','now','now');");
            await ExecuteAsync(connection, await ReadMigrationAsync("0015_LibraryTypesAndLocalMedia.sql"));
            await ExecuteAsync(connection, await ReadMigrationAsync("0031_MediaFilePartsAndFolderPaths.sql"));

            Assert.Equal("Standard", await ScalarAsync(connection, "SELECT LibraryType FROM Libraries WHERE Id=1"));
            Assert.Equal("0", await ScalarAsync(connection, "SELECT IsFolder FROM Libraries WHERE Id=1"));
            await ExecuteAsync(connection, "UPDATE Libraries SET IsFolder=1 WHERE Id=1; INSERT INTO MediaFiles(MovieId,FilePath,NormalizedPath,FileName,MediaType,PartIndex,FolderRelativePath,CreatedAt,UpdatedAt) VALUES(1,'/root/FC2-Part10.mp4','/ROOT/FC2-PART10.MP4','FC2-Part10.mp4','Video',10,'Season 1/FC2-Part10.mp4','now','now');");
            Assert.Equal("10", await ScalarAsync(connection, "SELECT PartIndex FROM MediaFiles WHERE MovieId=1"));
            Assert.Equal("Season 1/FC2-Part10.mp4", await ScalarAsync(connection, "SELECT FolderRelativePath FROM MediaFiles WHERE MovieId=1"));
            await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(connection, "UPDATE MediaFiles SET PartIndex=0 WHERE Id=1"));
        } finally {
            SqliteConnection.ClearAllPools();
            try { File.Delete(database); } catch { }
        }
    }

    [Fact]
    public async Task ManualGroupsMigrationFollowsFolderAndPartMigrationOnOldDatabaseCopy()
    {
        string database = Path.Combine(Path.GetTempPath(), $"lmm-groups-{Guid.NewGuid():N}.db");
        try {
            await using var connection = new SqliteConnection($"Data Source={database}");
            await connection.OpenAsync();
            await ExecuteAsync(connection, await ReadMigrationAsync("0001_InitialSchema.sql"));
            await ExecuteAsync(connection, await ReadMigrationAsync("0015_LibraryTypesAndLocalMedia.sql"));
            await ExecuteAsync(connection, await ReadMigrationAsync("0031_MediaFilePartsAndFolderPaths.sql"));
            await ExecuteAsync(connection, await ReadMigrationAsync("0032_ManualMovieGroups.sql"));
            Assert.Equal("32", await ScalarAsync(connection, "SELECT Value FROM DatabaseMetadata WHERE Key='SchemaVersion'"));
            Assert.Equal("MovieGroups", await ScalarAsync(connection, "SELECT name FROM sqlite_master WHERE type='table' AND name='MovieGroups'"));
            Assert.Equal("MovieGroupMembers", await ScalarAsync(connection, "SELECT name FROM sqlite_master WHERE type='table' AND name='MovieGroupMembers'"));
        } finally {
            SqliteConnection.ClearAllPools();
            try { File.Delete(database); } catch { }
        }
    }

    private static Task<string> ReadMigrationAsync(string name) => File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", name));

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync());
    }
}

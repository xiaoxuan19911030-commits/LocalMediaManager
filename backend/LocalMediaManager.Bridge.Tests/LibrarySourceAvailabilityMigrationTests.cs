using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class LibrarySourceAvailabilityMigrationTests
{
    [Fact]
    public async Task ExistingLibrariesRemainEnabledAndDefaultToLocalOnline()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await ExecuteAsync(connection, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "0001_InitialSchema.sql")));
        await ExecuteAsync(connection, "INSERT INTO Libraries(Name,IsEnabled,SortOrder,CreatedAt,UpdatedAt) VALUES('Existing',1,0,'now','now')");
        await ExecuteAsync(connection, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "0015_LibraryTypesAndLocalMedia.sql")));
        await ExecuteAsync(connection, await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", "0019_LibrarySourceAvailability.sql")));

        Assert.Equal("LocalStorage", await ScalarTextAsync(connection, "SELECT SourceType FROM Libraries"));
        Assert.Equal("Online", await ScalarTextAsync(connection, "SELECT AvailabilityStatus FROM Libraries"));
        Assert.Equal("1", await ScalarTextAsync(connection, "SELECT IsEnabled FROM Libraries"));
        await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(connection, "UPDATE Libraries SET SourceType='Unknown'"));
        await Assert.ThrowsAsync<SqliteException>(() => ExecuteAsync(connection, "UPDATE Libraries SET AvailabilityStatus='Unknown'"));
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarTextAsync(SqliteConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync());
    }
}

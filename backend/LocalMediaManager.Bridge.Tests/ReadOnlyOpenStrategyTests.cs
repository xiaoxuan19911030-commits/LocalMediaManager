using System.Diagnostics;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ReadOnlyOpenStrategyTests(ITestOutputHelper output)
{
    [Fact]
    public void ImageReadConnectionsBoundProviderOpenWait()
    {
        var cover = new SqliteConnectionStringBuilder(CoverResolver.ConnectionStringFor("cover.db"));
        Assert.Equal(SqliteOpenMode.ReadOnly, cover.Mode);
        Assert.Equal(SqliteCacheMode.Private, cover.Cache);
        Assert.Equal(2, cover.DefaultTimeout);

        var image = new SqliteConnectionStringBuilder(ImageAssetService.ConnectionStringFor("image.db", SqliteOpenMode.ReadOnly));
        Assert.Equal(SqliteOpenMode.ReadOnly, image.Mode);
        Assert.Equal(SqliteCacheMode.Private, image.Cache);
        Assert.Equal(2, image.DefaultTimeout);

        var writer = new SqliteConnectionStringBuilder(ImageAssetService.ConnectionStringFor("image.db", SqliteOpenMode.ReadWrite));
        Assert.Equal(30, writer.DefaultTimeout);
    }

    [Fact]
    public async Task FiftyConcurrentCoverOpensCompareBothReleaseStrategiesWithWriter()
    {
        string directory = Path.Combine(Path.GetTempPath(), "lmm-readonly-ab-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, "test.db");
        try {
            await using (SqliteConnection setup = new($"Data Source={path}")) {
                await setup.OpenAsync();
                await using SqliteCommand command = setup.CreateCommand();
                command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE Items(Id INTEGER PRIMARY KEY, Value TEXT); INSERT INTO Items(Value) VALUES('x');";
                await command.ExecuteNonQueryAsync();
            }
            await Measure("1.4.3 Shared/NoPool", path, SqliteCacheMode.Shared, false);
            await Measure("1.4.4 Shared/Pool", path, SqliteCacheMode.Shared, true);
            await Measure("Current Private/Pool", path, SqliteCacheMode.Private, true);
            await Measure("Private/NoPool reference", path, SqliteCacheMode.Private, false);
        } finally {
            using SqliteConnection pooled = new(new SqliteConnectionStringBuilder {
                DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Shared, Pooling = true,
            }.ToString());
            SqliteConnection.ClearPool(pooled);
            using SqliteConnection privatePooled = new(new SqliteConnectionStringBuilder {
                DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = true,
            }.ToString());
            SqliteConnection.ClearPool(privatePooled);
            using SqliteConnection setupPool = new($"Data Source={path}");
            SqliteConnection.ClearPool(setupPool);
            Directory.Delete(directory, true);
        }
    }

    private async Task Measure(string label, string path, SqliteCacheMode cache, bool pooling)
    {
        // One background writer and a dashboard-style read run alongside 50 cover opens.
        Task writer = Task.Run(async () => {
            await using SqliteConnection connection = new($"Data Source={path}");
            await connection.OpenAsync();
            for (int i = 0; i < 20; i++) {
                await using SqliteCommand command = connection.CreateCommand();
                command.CommandText = "UPDATE Items SET Value=$value WHERE Id=1";
                command.Parameters.AddWithValue("$value", i.ToString());
                await command.ExecuteNonQueryAsync();
                await Task.Delay(5);
            }
        });
        Task dashboard = OpenAndRead(path, cache, pooling);
        double[] values = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(async () => {
            long start = Stopwatch.GetTimestamp();
            await OpenAndRead(path, cache, pooling);
            return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        })));
        await Task.WhenAll(writer, dashboard);
        Array.Sort(values);
        output.WriteLine($"{label}: P50={values[24]:F2}ms P95={values[47]:F2}ms Max={values[49]:F2}ms");
        Assert.True(values[49] < 5000, $"{label} maximum open/read exceeded 5 seconds: {values[49]:F2}ms");
    }

    private static async Task OpenAndRead(string path, SqliteCacheMode cache, bool pooling)
    {
        await using SqliteConnection connection = new(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Cache = cache, Pooling = pooling,
        }.ToString());
        await connection.OpenAsync();
        await using SqliteCommand pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=750;";
        await pragma.ExecuteNonQueryAsync();
        await using SqliteCommand read = connection.CreateCommand();
        read.CommandText = "SELECT Value FROM Items WHERE Id=1";
        await read.ExecuteScalarAsync();
    }
}

using System.Reflection;
using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

public sealed class ActorProfileSqliteAccessTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-actor-profile-sqlite-" + Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "LocalMediaManager.db");

    [Fact]
    public async Task RecoverInterruptedAsync_WritesWhileReadOnlySharedConnectionIsOpen()
    {
        Directory.CreateDirectory(root);
        await using (SqliteConnection setup = new(new SqliteConnectionStringBuilder {
            DataSource = Database,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
        }.ToString())) {
            await setup.OpenAsync();
            await using SqliteCommand command = setup.CreateCommand();
            command.CommandText = """
                CREATE TABLE Tasks(
                    Id INTEGER PRIMARY KEY,
                    TaskType TEXT NOT NULL,
                    Status TEXT NOT NULL,
                    Stage TEXT NOT NULL,
                    ErrorMessage TEXT,
                    UpdatedAt TEXT NOT NULL
                );
                INSERT INTO Tasks(Id,TaskType,Status,Stage,UpdatedAt)
                VALUES(1,'ActorProfileComplete','Running','Running','before');
                """;
            await command.ExecuteNonQueryAsync();
        }

        await using SqliteConnection readOnly = new(new SqliteConnectionStringBuilder {
            DataSource = Database,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Shared,
        }.ToString());
        await readOnly.OpenAsync();

        var service = new ActorProfileCompleteTaskService(Database, null!, null!);
        MethodInfo recover = typeof(ActorProfileCompleteTaskService).GetMethod(
            "RecoverInterruptedAsync",
            BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new MissingMethodException(nameof(ActorProfileCompleteTaskService), "RecoverInterruptedAsync");

        await (Task)(recover.Invoke(service, [CancellationToken.None])
            ?? throw new InvalidOperationException("RecoverInterruptedAsync returned null."));

        await using SqliteConnection verify = new(new SqliteConnectionStringBuilder {
            DataSource = Database,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
        }.ToString());
        await verify.OpenAsync();
        await using SqliteCommand status = verify.CreateCommand();
        status.CommandText = "SELECT Status FROM Tasks WHERE Id=1";
        Assert.Equal("Pending", Convert.ToString(await status.ExecuteScalarAsync()));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, recursive: true); } catch { }
        return Task.CompletedTask;
    }
}

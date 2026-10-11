using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class TaskCenterSqliteConcurrencyTests
{
    [Fact]
    public async Task Page_and_logs_survive_a_short_exclusive_writer_window()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lmm-task-center-{Guid.NewGuid():N}.db");
        try
        {
            await using (var setup = new SqliteConnection($"Data Source={path};Mode=ReadWriteCreate;Cache=Private"))
            {
                await setup.OpenAsync();
                await using var command = setup.CreateCommand();
                command.CommandText = """
                    CREATE TABLE Tasks(
                        Id INTEGER PRIMARY KEY, TaskType TEXT NOT NULL, Status TEXT NOT NULL,
                        Progress REAL NOT NULL, TotalItems INTEGER NOT NULL, CompletedItems INTEGER NOT NULL,
                        ErrorMessage TEXT, CreatedAt TEXT NOT NULL, StartedAt TEXT, CompletedAt TEXT,
                        PayloadJson TEXT, Stage TEXT, Provider TEXT, RetryCount INTEGER NOT NULL,
                        CurrentMovieId INTEGER, ResultSummary TEXT);
                    CREATE TABLE TaskLogs(Id INTEGER PRIMARY KEY, TaskId INTEGER NOT NULL, Level TEXT NOT NULL, Message TEXT NOT NULL, CreatedAt TEXT NOT NULL);
                    CREATE TABLE Libraries(Id INTEGER PRIMARY KEY, Name TEXT NOT NULL);
                    CREATE TABLE Movies(Id INTEGER PRIMARY KEY, Code TEXT, Title TEXT);
                    CREATE TABLE MediaFiles(Id INTEGER PRIMARY KEY, MovieId INTEGER, IsPrimary INTEGER, MediaType TEXT, FileName TEXT);
                    INSERT INTO Tasks VALUES(1,'Scan','Running',50,10,5,NULL,'2026-01-01T00:00:00Z',NULL,NULL,NULL,'Running',NULL,0,NULL,NULL);
                    INSERT INTO TaskLogs VALUES(1,1,'Info','scan started','2026-01-01T00:00:00Z');
                    """;
                await command.ExecuteNonQueryAsync();
            }

            await using var holder = new SqliteConnection($"Data Source={path};Mode=ReadWrite;Cache=Private;Default Timeout=1");
            await holder.OpenAsync();
            await using (var begin = holder.CreateCommand())
            {
                begin.CommandText = "BEGIN EXCLUSIVE";
                await begin.ExecuteNonQueryAsync();
            }
            await using var hold = holder.CreateCommand();
            hold.CommandText = "UPDATE Tasks SET Progress=51 WHERE Id=1";
            await hold.ExecuteNonQueryAsync();

            Task<TaskPageDto> page = ProductReader.ReadTasksPageAsync(path, 20, 0);
            Task<IReadOnlyList<TaskLogDto>> logs = ProductReader.ReadTaskLogsAsync(path, 1, 20);
            await Task.Delay(1100);
            await using (var rollback = holder.CreateCommand())
            {
                rollback.CommandText = "ROLLBACK";
                await rollback.ExecuteNonQueryAsync();
            }

            TaskPageDto pageResult = await page;
            IReadOnlyList<TaskLogDto> logResult = await logs;
            Assert.Single(pageResult.Items);
            Assert.Single(logResult);
        }
        finally
        {
            try { File.Delete(path); } catch { }
            try { File.Delete(path + "-wal"); File.Delete(path + "-shm"); } catch { }
        }
    }
}

using Microsoft.Data.Sqlite;
using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class CustomAutomationPlanServiceTests
{
    [Fact]
    public async Task CustomPlanPersistsAndBuiltInPlanCannotBeReused()
    {
        await using SqliteConnection db = await OpenAsync();
        await ExecAsync(db, """
            CREATE TABLE AutomationPlans(Id INTEGER PRIMARY KEY AUTOINCREMENT,PlanKey TEXT UNIQUE,Name TEXT,Description TEXT,TaskType TEXT,IsBuiltIn INTEGER,IsEnabled INTEGER,SortOrder INTEGER,PayloadJson TEXT,LastStatus TEXT,LastTaskId INTEGER,CreatedAt TEXT,UpdatedAt TEXT);
            CREATE TABLE AutomationPlanSchedules(Id INTEGER PRIMARY KEY AUTOINCREMENT,PlanId INTEGER,ScheduleKey TEXT,Name TEXT,TaskType TEXT,IsEnabled INTEGER,ScheduleKind TEXT,IntervalMinutes INTEGER,RunAt TEXT,DaysOfWeekMask INTEGER,PayloadJson TEXT,LastRunAt TEXT,NextRunAt TEXT,LastOccurrenceKey TEXT,LastStatus TEXT,LastTaskId INTEGER,SortOrder INTEGER,CreatedAt TEXT,UpdatedAt TEXT);
            INSERT INTO AutomationPlans(PlanKey,Name,TaskType,IsBuiltIn,IsEnabled,SortOrder,PayloadJson,CreatedAt,UpdatedAt) VALUES ('library_scan','内置','LibraryScan',1,0,0,'{}',datetime('now'),datetime('now'));
            """);
        var service = new CustomAutomationPlanService(db.DataSource);
        CustomAutomationPlanSummary plan = await service.CreateAsync(new("quality_check", "完整度检查", "只读检查", AutomationCheckKind.MetadataCompleteness, "daily", RunAt: "02:30"));
        Assert.Equal("quality_check", plan.PlanKey);
        Assert.False(plan.IsEnabled);
        Assert.Equal(AutomationCheckKind.MetadataCompleteness, plan.Check);
        await Assert.ThrowsAsync<ArgumentException>(() => service.CreateAsync(new("library_scan", "冲突", null, AutomationCheckKind.OrphanResources, "manual")));
        await service.SetEnabledAsync(plan.Id, true);
        Assert.True(Assert.Single(await service.ReadAsync()).IsEnabled);
        await service.DeleteAsync(plan.Id);
        Assert.Empty(await service.ReadAsync());
    }

    [Fact]
    public async Task SafetyChecksAreReadOnlyAndReportThreeKinds()
    {
        await using SqliteConnection db = await OpenAsync();
        await ExecAsync(db, """
            CREATE TABLE Movies(Id INTEGER PRIMARY KEY,Code TEXT,Title TEXT,NfoPath TEXT,IsScraped INTEGER,Description TEXT);
            CREATE TABLE Tasks(Id INTEGER PRIMARY KEY,TaskType TEXT,Status TEXT,CreatedAt TEXT,StartedAt TEXT);
            CREATE TABLE RetainedResources(Id INTEGER PRIMARY KEY,Kind TEXT,Path TEXT,Classification TEXT);
            INSERT INTO Movies VALUES(1,'A-1','缺资料','',0,'');
            INSERT INTO Movies VALUES(2,'A-2','完整','movie.nfo',1,'ok');
            INSERT INTO Tasks VALUES(1,'Sync','Running',datetime('now','-3 hours'),datetime('now','-3 hours'));
            INSERT INTO RetainedResources VALUES(1,'Image','/tmp/orphan.jpg','Possible');
            """);
        var service = new CustomAutomationPlanService(db.DataSource);
        AutomationCheckReport metadata = await service.RunCheckAsync(AutomationCheckKind.MetadataCompleteness);
        AutomationCheckReport orphan = await service.RunCheckAsync(AutomationCheckKind.OrphanResources);
        AutomationCheckReport running = await service.RunCheckAsync(AutomationCheckKind.LongRunningTasks, TimeSpan.FromHours(2));
        Assert.Equal(1, metadata.Affected);
        Assert.Equal(1, orphan.Affected);
        Assert.Equal(1, running.Affected);
        Assert.All(new[] { metadata, orphan, running }, report => Assert.True(report.IsReadOnly));
        Assert.Equal(2, await ScalarAsync(db, "SELECT COUNT(*) FROM Movies"));
    }

    private static async Task<SqliteConnection> OpenAsync()
    {
        string path = Path.Combine(Path.GetTempPath(), $"lmm-custom-plan-{Guid.NewGuid():N}.db");
        var db = new SqliteConnection($"Data Source={path}");
        await db.OpenAsync();
        return db;
    }
    private static async Task ExecAsync(SqliteConnection db, string sql) { await using var c = db.CreateCommand(); c.CommandText = sql; await c.ExecuteNonQueryAsync(); }
    private static async Task<long> ScalarAsync(SqliteConnection db, string sql) { await using var c = db.CreateCommand(); c.CommandText = sql; return Convert.ToInt64(await c.ExecuteScalarAsync()); }
}

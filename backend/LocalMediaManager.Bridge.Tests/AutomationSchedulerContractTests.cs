using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class AutomationSchedulerContractTests
{
    [Fact]
    public async Task FreshSchemaHasFourPlansAndTwoLibraryScanSchedules()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            Assert.Equal(4, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE IsBuiltIn=1"));
            Assert.Equal(4, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE IsBuiltIn=1 AND IsEnabled=0"));
            Assert.Equal(2, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlanSchedules WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')"));
            Assert.Equal(60, await ScalarLong(c, "SELECT IntervalMinutes FROM AutomationPlanSchedules WHERE ScheduleKey='incremental'"));
            Assert.Equal("03:00", await ScalarText(c, "SELECT RunAt FROM AutomationPlanSchedules WHERE ScheduleKey='full'"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE PlanKey IN ('incremental_scan','full_scan')"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE '%Retry%'"));
        });
    }

    [Fact]
    public async Task BuiltInsAreProtectedAndScheduleSettingsPersistSeparately()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            await Assert.ThrowsAsync<SqliteException>(() => Execute(c, "DELETE FROM AutomationPlans WHERE PlanKey='cleanup'"));
            long parent = await ScalarLong(c, "SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan'");
            long incremental = await ScalarLong(c, "SELECT Id FROM AutomationPlanSchedules WHERE ScheduleKey='incremental'");
            var store = new AutomationPlanStore(c.DataSource);
            await store.SetPlanEnabledAsync(parent, true);
            await store.SetScheduleAsync(incremental, new(true, "weekly", null, "02:30", 127));
            AutomationPlan saved = (await store.ReadPlanAsync(parent))!;
            Assert.True(saved.IsEnabled);
            AutomationSchedule child = Assert.Single(saved.Schedules, s => s.ScheduleKey == "incremental");
            Assert.True(child.IsEnabled); Assert.Equal("weekly", child.ScheduleKind); Assert.Equal("02:30", child.RunAt);
        });
    }

    [Fact]
    public void CoreUsesChildOccurrenceKeysAndFullScanIsASeparateSchedule()
    {
        AutomationScheduleDefinition full = AutomationSchedulerCore.BuiltInSchedules.Single(s => s.ScheduleKey == "full");
        DateTimeOffset now = new(2026, 10, 21, 4, 0, 0, TimeSpan.Zero);
        AutomationTriggerDecision decision = AutomationSchedulerCore.Evaluate(full, new(AutomationSchedulerCore.LibraryScanPlanKey, "full", true, null, null), now, TimeZoneInfo.Utc);
        Assert.True(decision.ShouldTrigger); Assert.Contains(":full:", decision.OccurrenceKey);
        AutomationTriggerDecision duplicate = AutomationSchedulerCore.Evaluate(full, new(AutomationSchedulerCore.LibraryScanPlanKey, "full", true, decision.OccurrenceKey, decision.ScheduledForUtc), now, TimeZoneInfo.Utc);
        Assert.False(duplicate.ShouldTrigger); Assert.Equal("DUPLICATE_OCCURRENCE", duplicate.Reason);
    }

    private static async Task WithFreshDatabaseAsync(Func<SqliteConnection, Task> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-automation-contract-tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { await DatabaseUpgradeRunner.InitializeFreshAsync(root); await using var c = new SqliteConnection($"Data Source={Path.Combine(root, "data", "LocalMediaManager.db")}"); await c.OpenAsync(); await Execute(c, "PRAGMA foreign_keys=ON"); await action(c); }
        finally { SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private static async Task Execute(SqliteConnection c, string sql)
    { await using var q = c.CreateCommand(); q.CommandText = sql; await q.ExecuteNonQueryAsync(); }
    private static async Task<long> ScalarLong(SqliteConnection c, string sql)
    { await using var q = c.CreateCommand(); q.CommandText = sql; return Convert.ToInt64(await q.ExecuteScalarAsync()); }
    private static async Task<string?> ScalarText(SqliteConnection c, string sql)
    { await using var q = c.CreateCommand(); q.CommandText = sql; return Convert.ToString(await q.ExecuteScalarAsync()); }
}

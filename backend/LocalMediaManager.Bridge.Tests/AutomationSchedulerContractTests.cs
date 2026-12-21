using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class AutomationSchedulerContractTests
{
    [Fact]
    public async Task FreshSchemaHasFivePlansAndTwoLibraryScanSchedules()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            Assert.Equal(5, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE IsBuiltIn=1"));
            Assert.Equal(5, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE IsBuiltIn=1 AND IsEnabled=0"));
            Assert.Equal(2, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlanSchedules WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')"));
            Assert.Equal("daily", await ScalarText(c, "SELECT ScheduleKind FROM AutomationPlanSchedules WHERE ScheduleKey='incremental'"));
            Assert.Equal("01:30", await ScalarText(c, "SELECT RunAt FROM AutomationPlanSchedules WHERE ScheduleKey='incremental'"));
            Assert.Equal("weekly", await ScalarText(c, "SELECT ScheduleKind FROM AutomationPlanSchedules WHERE ScheduleKey='full'"));
            Assert.Equal("01:30", await ScalarText(c, "SELECT RunAt FROM AutomationPlanSchedules WHERE ScheduleKey='full'"));
            Assert.Equal(64, await ScalarLong(c, "SELECT DaysOfWeekMask FROM AutomationPlanSchedules WHERE ScheduleKey='full'"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM AutomationPlans WHERE PlanKey IN ('incremental_scan','full_scan')"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM sqlite_master WHERE name LIKE '%Retry%'"));
        });
    }

    [Fact]
    public async Task DailyCleanupKeepsRecoveryEvidenceAndUsesActualElapsedTime()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            DateTimeOffset now = DateTimeOffset.UtcNow;
            string completed = now.AddHours(-25).ToString("O");
            string recentFailure = now.AddHours(-47).ToString("O");
            string oldFailure = now.AddHours(-49).ToString("O");
            await Execute(c, $"""
                INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,CompletedAt,UpdatedAt) VALUES
                  (101,'Sync','Completed','{completed}','{completed}','{completed}'),
                  (102,'DeleteResources','Failed','{oldFailure}','{oldFailure}','{oldFailure}'),
                  (103,'Sync','Failed','{recentFailure}','{recentFailure}','{recentFailure}'),
                  (104,'OrphanResourceScan','Completed','{completed}','{completed}','{completed}');
                INSERT INTO RetainedResources(Id,OriginalMovieId,Kind,PathKey,UpdatedAt)
                  VALUES(102,999,'Metadata','maintenance:102','{oldFailure}');
                INSERT INTO DeleteProtections(ProtectionKey,ResourceId,TaskId,PlanJson,BackupPath,CreatedAt)
                  VALUES('maintenance:102',102,102,char(123)||char(125),'fixture','{oldFailure}');
                INSERT INTO TaskLogs(TaskId,Level,Message,CreatedAt)
                  SELECT Id,'Info','fixture',CreatedAt FROM Tasks WHERE Id BETWEEN 101 AND 104;
                UPDATE OrphanResourceScan SET LastTaskId=104,CompletedTaskId=104 WHERE Id=1;
                """);
            var store = new AutomationPlanStore(c.DataSource);
            AutomationPlan plan = Assert.Single(await store.ReadPlansAsync(), p => p.PlanKey == "cleanup");
            var handler = new AutomationMaintenanceHandler(null!, c.DataSource);
            await handler.CleanupAsync(plan, Assert.Single(plan.Schedules), CancellationToken.None);

            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM Tasks WHERE Id IN (101,104)"));
            Assert.Equal(2, await ScalarLong(c, "SELECT COUNT(*) FROM Tasks WHERE Id IN (102,103)"));
            Assert.Equal(2, await ScalarLong(c, "SELECT COUNT(*) FROM TaskLogs WHERE TaskId IN (102,103)"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM TaskLogs WHERE TaskId IN (101,104)"));
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM OrphanResourceScan WHERE LastTaskId IS NOT NULL"));
            Assert.Equal(104, await ScalarLong(c, "SELECT CompletedTaskId FROM OrphanResourceScan WHERE Id=1"));
        });
    }

    [Fact]
    public async Task DailyCleanupUsesBoundedBatches()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            string old = DateTimeOffset.UtcNow.AddDays(-4).ToString("O");
            await Execute(c, $"""
                WITH RECURSIVE n(x) AS (VALUES(1) UNION ALL SELECT x+1 FROM n WHERE x<300)
                INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,CompletedAt,UpdatedAt)
                SELECT 1000+x,'Sync','Completed','{old}','{old}','{old}' FROM n;
                """);
            var store = new AutomationPlanStore(c.DataSource);
            AutomationPlan plan = Assert.Single(await store.ReadPlansAsync(), p => p.PlanKey == "cleanup");
            var handler = new AutomationMaintenanceHandler(null!, c.DataSource);
            await handler.CleanupAsync(plan, Assert.Single(plan.Schedules), CancellationToken.None);
            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM Tasks WHERE Id BETWEEN 1001 AND 1300"));
        });
    }

    [Fact]
    public async Task CleanupPlanRecordsActualCountsAndOnlyDeletesExpiredGeneratedReports()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(c.DataSource)!)!;
            string reports = Path.Combine(root, "reports");
            Directory.CreateDirectory(reports);
            string generated = Path.Combine(reports, "metadata-completion-101-20260101-120000.csv");
            string downloaded = Path.Combine(reports, "metadata-manual-catalog.csv");
            File.WriteAllText(generated, "generated");
            File.WriteAllText(downloaded, "user download");
            File.SetLastWriteTimeUtc(generated, DateTime.UtcNow.AddDays(-91));
            File.SetLastWriteTimeUtc(downloaded, DateTime.UtcNow.AddDays(-91));
            string old = DateTimeOffset.UtcNow.AddHours(-50).ToString("O");
            await Execute(c, $"INSERT INTO Tasks(Id,TaskType,Status,CreatedAt,CompletedAt,UpdatedAt) VALUES (210,'Sync','Completed','{old}','{old}','{old}'),(211,'Sync','Failed','{old}','{old}','{old}')");
            var status = new AutomationCleanupStatusStore(root);
            Assert.All(await status.ReadAsync(), item => { Assert.Null(item.LastExecutedAt); Assert.Null(item.CheckedCount); });
            var plans = new AutomationPlanStore(c.DataSource);
            AutomationPlan plan = Assert.Single(await plans.ReadPlansAsync(), p => p.PlanKey == "cleanup");
            Assert.False(plan.IsEnabled);
            await plans.SetScheduleAsync(Assert.Single(plan.Schedules).Id, new(true, "daily", null, "00:00", 127));
            var handler = new AutomationMaintenanceHandler(null!, c.DataSource, status, reports);
            var scheduler = new UnifiedAutomationScheduler(plans);
            scheduler.RegisterHandler("Cleanup", handler.CleanupAsync);
            await scheduler.RunOnceAsync();
            Assert.True(File.Exists(generated));
            Assert.Equal(2, await ScalarLong(c, "SELECT COUNT(*) FROM Tasks WHERE Id IN (210,211)"));
            Assert.All(await status.ReadAsync(), item => Assert.Null(item.LastExecutedAt));

            await plans.SetPlanEnabledAsync(plan.Id, true);
            AutomationPlan saved = (await plans.ReadPlanAsync(plan.Id))!;
            Assert.True(saved.IsEnabled);
            Assert.Equal("00:00", Assert.Single(saved.Schedules).RunAt);
            await scheduler.RunOnceAsync();

            Assert.Equal(0, await ScalarLong(c, "SELECT COUNT(*) FROM Tasks WHERE Id IN (210,211)"));
            Assert.False(File.Exists(generated));
            Assert.True(File.Exists(downloaded));
            var items = await new AutomationCleanupStatusStore(root).ReadAsync();
            Assert.Equal(5, items.Count);
            Assert.Equal(1, Assert.Single(items, item => item.Key == "completed_tasks").DeletedCount);
            Assert.Equal(1, Assert.Single(items, item => item.Key == "failed_tasks").DeletedCount);
            Assert.Equal(1, Assert.Single(items, item => item.Key == "metadata_reports").DeletedCount);
            foreach (string key in new[] { "completed_tasks", "failed_tasks", "metadata_reports", "temp_maintenance" }) {
                var rule = Assert.Single(items, item => item.Key == key);
                Assert.NotNull(rule.LastExecutedAt);
                Assert.Equal("Completed", rule.Status);
                Assert.Null(rule.FailureReason);
            }
        });
    }

    [Fact]
    public async Task CleanupFailurePersistsReasonWithoutDiscardingOtherItemResults()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            string root = Path.GetDirectoryName(Path.GetDirectoryName(c.DataSource)!)!;
            string reports = Path.Combine(root, "reports");
            Directory.CreateDirectory(reports);
            string lockedReport = Path.Combine(reports, "metadata-completion-303-20260101-120000.csv");
            File.WriteAllText(lockedReport, "generated");
            File.SetLastWriteTimeUtc(lockedReport, DateTime.UtcNow.AddDays(-91));
            var status = new AutomationCleanupStatusStore(root);
            var plans = new AutomationPlanStore(c.DataSource);
            AutomationPlan plan = Assert.Single(await plans.ReadPlansAsync(), p => p.PlanKey == "cleanup");
            var handler = new AutomationMaintenanceHandler(null!, c.DataSource, status, reports);
            using (var lockHandle = new FileStream(lockedReport, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                await Assert.ThrowsAsync<InvalidOperationException>(() => handler.CleanupAsync(plan, Assert.Single(plan.Schedules), CancellationToken.None));
                Assert.True(File.Exists(lockedReport));
                var items = await status.ReadAsync();
                Assert.Equal("Failed", Assert.Single(items, item => item.Key == "metadata_reports").Status);
                Assert.NotNull(Assert.Single(items, item => item.Key == "metadata_reports").FailureReason);
                Assert.Equal("Completed", Assert.Single(items, item => item.Key == "completed_tasks").Status);
            }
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
    public async Task LeaseRenewalExtendsOwnershipAndBlocksSecondOwner()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            long planId = await ScalarLong(c, "SELECT Id FROM AutomationPlans WHERE PlanKey='cleanup'");
            long scheduleId = await ScalarLong(c, "SELECT Id FROM AutomationPlanSchedules WHERE PlanId=$plan LIMIT 1", ("$plan", planId));
            var store = new AutomationPlanStore(c.DataSource);
            Assert.True(await store.TryAcquireLeaseAsync(planId, scheduleId, "owner-a", TimeSpan.FromMilliseconds(20)));
            await Task.Delay(40);
            Assert.True(await store.RenewLeaseAsync(scheduleId, "owner-a", TimeSpan.FromMinutes(2)));
            string expires = await ScalarText(c, "SELECT ExpiresAt FROM AutomationPlanLeases WHERE ScheduleId=$id", ("$id", scheduleId)) ?? "";
            Assert.True(DateTimeOffset.Parse(expires) > DateTimeOffset.UtcNow.AddMinutes(1));
            Assert.False(await store.TryAcquireLeaseAsync(planId, scheduleId, "owner-b", TimeSpan.FromMinutes(2)));
        });
    }

    [Fact]
    public void CoreUsesChildOccurrenceKeysAndFullScanIsASeparateSchedule()
    {
        AutomationScheduleDefinition full = AutomationSchedulerCore.BuiltInSchedules.Single(s => s.PlanKey == AutomationSchedulerCore.LibraryScanPlanKey && s.ScheduleKey == "full");
        DateTimeOffset now = new(2026, 10, 21, 4, 0, 0, TimeSpan.Zero);
        AutomationTriggerDecision decision = AutomationSchedulerCore.Evaluate(full, new(AutomationSchedulerCore.LibraryScanPlanKey, "full", true, null, null), now, TimeZoneInfo.Utc);
        Assert.True(decision.ShouldTrigger); Assert.Contains(":full:", decision.OccurrenceKey);
        AutomationTriggerDecision duplicate = AutomationSchedulerCore.Evaluate(full, new(AutomationSchedulerCore.LibraryScanPlanKey, "full", true, decision.OccurrenceKey, decision.ScheduledForUtc), now, TimeZoneInfo.Utc);
        Assert.False(duplicate.ShouldTrigger); Assert.Equal("DUPLICATE_OCCURRENCE", duplicate.Reason);
    }

    [Fact]
    public void DailyIncrementalScanDoesNotBecomeHourlyAfterItRuns()
    {
        AutomationScheduleDefinition incremental = AutomationSchedulerCore.BuiltInSchedules.Single(s =>
            s.PlanKey == AutomationSchedulerCore.LibraryScanPlanKey && s.ScheduleKey == AutomationSchedulerCore.IncrementalScanScheduleKey);
        DateTimeOffset firstNow = new(2026, 11, 4, 3, 0, 0, TimeSpan.Zero);
        AutomationTriggerDecision first = AutomationSchedulerCore.Evaluate(incremental,
            new(AutomationSchedulerCore.LibraryScanPlanKey, incremental.ScheduleKey, true, null, null), firstNow, TimeZoneInfo.Utc);

        Assert.True(first.ShouldTrigger);
        Assert.Equal(new DateTimeOffset(2026, 11, 4, 1, 30, 0, TimeSpan.Zero), first.ScheduledForUtc);

        DateTimeOffset? next = AutomationSchedulerCore.GetNextOccurrence(
            incremental, firstNow, first.ScheduledForUtc, TimeZoneInfo.Utc);
        Assert.True(next.HasValue);
        Assert.Equal(new DateTimeOffset(2026, 11, 5, 1, 30, 0, TimeSpan.Zero), next.Value);

        AutomationTriggerDecision sameDay = AutomationSchedulerCore.Evaluate(incremental,
            new(AutomationSchedulerCore.LibraryScanPlanKey, incremental.ScheduleKey, true, first.OccurrenceKey, first.ScheduledForUtc),
            firstNow.AddHours(1), TimeZoneInfo.Utc);
        Assert.False(sameDay.ShouldTrigger);
        Assert.Equal("DUPLICATE_OCCURRENCE", sameDay.Reason);
    }

    [Fact]
    public async Task SchedulerMarksSundayIncrementalSkippedByFullAndSurvivesHandlerException()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            await Execute(c, "UPDATE AutomationPlans SET IsEnabled=1 WHERE PlanKey='library_scan'");
            await Execute(c, "UPDATE AutomationPlanSchedules SET IsEnabled=1, ScheduleKind='daily', RunAt='00:01', DaysOfWeekMask=127 WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')");
            var store = new AutomationPlanStore(c.DataSource);
            var scheduler = new UnifiedAutomationScheduler(store, TimeSpan.FromMinutes(10));
            var executedSchedules = new List<string>();
            bool fullThrewOnce = false;
            scheduler.RegisterHandler("LibraryScan", (_, schedule, _) => {
                executedSchedules.Add(schedule.ScheduleKey);
                if (!fullThrewOnce && schedule.ScheduleKey == "full") {
                    fullThrewOnce = true;
                    throw new InvalidOperationException("simulated transient handler error");
                }
                return Task.FromResult<long?>(null);
            });

            // First tick: full fails cleanly without throwing out of RunOnceAsync.
            await scheduler.RunOnceAsync(CancellationToken.None);
            Assert.True(fullThrewOnce);
            // Reset both schedules and prior run records so second tick runs full cleanly and marks incremental SkippedByFull.
            executedSchedules.Clear();
            await Execute(c, "DELETE FROM AutomationPlanRuns WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')");
            await Execute(c, "UPDATE AutomationPlanSchedules SET LastOccurrenceKey=NULL, LastRunAt=NULL, LastStatus=NULL WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan')");
            await scheduler.RunOnceAsync(CancellationToken.None);
            // Third tick must NOT trigger incremental again on the same day.
            await scheduler.RunOnceAsync(CancellationToken.None);

            Assert.Contains("full", executedSchedules);
            Assert.DoesNotContain("incremental", executedSchedules);
            string? incStatus = await ScalarText(c, "SELECT LastStatus FROM AutomationPlanSchedules WHERE PlanId=(SELECT Id FROM AutomationPlans WHERE PlanKey='library_scan') AND ScheduleKey='incremental'");
            Assert.Equal("SkippedByFull", incStatus);
        });
    }

    [Fact]
    public async Task EnsureBuiltInPlansAppliesStaggeredFactoryDefaultsOnFreshDatabase()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            // Simulate a 1-second tick between 0030 and 0036 SQL migrations updating LibraryScan schedules.
            await Execute(c, "UPDATE AutomationPlanSchedules SET UpdatedAt = datetime(CreatedAt, '+1 second') WHERE ScheduleKey IN ('incremental','full') AND TaskType='LibraryScan'");
            var store = new AutomationPlanStore(c.DataSource);
            await store.EnsureBuiltInPlansAsync();
            IReadOnlyList<AutomationPlan> plans = await store.ReadPlansAsync();
            foreach (AutomationPlan plan in plans)
            {
                if (plan.PlanKey == AutomationSchedulerCore.SmartAutoTagPlanKey
                    || plan.PlanKey == AutomationSchedulerCore.SubtitleAutoSyncPlanKey)
                {
                    Assert.False(plan.IsEnabled);
                    Assert.All(plan.Schedules, s =>
                    {
                        Assert.False(s.IsEnabled);
                        Assert.Null(s.NextRunAt);
                    });
                }
                else
                {
                    Assert.True(plan.IsEnabled, $"Built-in plan {plan.PlanKey} should default to enabled.");
                    Assert.All(plan.Schedules, s =>
                    {
                        Assert.True(s.IsEnabled, $"Schedule {plan.PlanKey}.{s.ScheduleKey} should default to enabled.");
                        Assert.NotNull(s.NextRunAt);
                    });
                }
            }

            AutomationSchedule Find(string planKey, string scheduleKey) =>
                plans.Single(p => p.PlanKey == planKey).Schedules.Single(s => s.ScheduleKey == scheduleKey);

            var expected = new (string PlanKey, string ScheduleKey, string Kind, string RunAt, int Mask)[]
            {
                (AutomationSchedulerCore.CleanupPlanKey, "default", "daily", "01:05", 127),
                (AutomationSchedulerCore.OrphanResourceScanPlanKey, "default", "weekly", "01:15", 64),
                (AutomationSchedulerCore.ActorProfileCompletePlanKey, "default", "weekly", "01:20", 64),
                (AutomationSchedulerCore.SmartAutoTagPlanKey, "default", "daily", "01:25", 127),
                (AutomationSchedulerCore.LibraryScanPlanKey, "incremental", "daily", "01:30", 127),
                (AutomationSchedulerCore.LibraryScanPlanKey, "full", "weekly", "01:30", 64),
                (AutomationSchedulerCore.MetadataSyncPlanKey, "default", "weekly", "01:35", 1),
                (AutomationSchedulerCore.HealthCheckPlanKey, "incremental", "daily", "01:40", 127),
                (AutomationSchedulerCore.HealthCheckPlanKey, "full", "weekly", "01:40", 64),
                (AutomationSchedulerCore.MissingScreenshotBackfillPlanKey, "default", "daily", "01:45", 127),
                (AutomationSchedulerCore.SubtitleAutoSyncPlanKey, "default", "daily", "02:10", 127),
                (AutomationSchedulerCore.DatabaseBackupPlanKey, "default", "daily", "10:00", 127),
            };
            foreach (var item in expected)
            {
                AutomationSchedule actual = Find(item.PlanKey, item.ScheduleKey);
                Assert.Equal(item.Kind, actual.ScheduleKind);
                Assert.Equal(item.RunAt, actual.RunAt);
                Assert.Equal(item.Mask, actual.DaysOfWeekMask);
            }
        });
    }

    [Fact]
    public async Task EnsureBuiltInPlansPreservesUserCustomizedOrEnabledLegacySchedules()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            var store = new AutomationPlanStore(c.DataSource);
            IReadOnlyList<AutomationPlan> initial = await store.ReadPlansAsync();
            AutomationPlan cleanup = initial.Single(p => p.PlanKey == AutomationSchedulerCore.CleanupPlanKey);
            AutomationPlan metadataSync = initial.Single(p => p.PlanKey == AutomationSchedulerCore.MetadataSyncPlanKey);

            await store.SetScheduleAsync(cleanup.Schedules.Single().Id, new(false, "daily", null, "11:00", 127));
            await store.SetPlanEnabledAsync(metadataSync.Id, true);

            await store.EnsureBuiltInPlansAsync();
            IReadOnlyList<AutomationPlan> after = await store.ReadPlansAsync();
            AutomationSchedule afterCleanup = after.Single(p => p.PlanKey == AutomationSchedulerCore.CleanupPlanKey).Schedules.Single();
            AutomationPlan afterMeta = after.Single(p => p.PlanKey == AutomationSchedulerCore.MetadataSyncPlanKey);

            Assert.Equal("daily", afterCleanup.ScheduleKind);
            Assert.Equal("11:00", afterCleanup.RunAt);
            Assert.False(after.Single(p => p.PlanKey == AutomationSchedulerCore.CleanupPlanKey).IsEnabled);
            Assert.True(afterMeta.IsEnabled);
            Assert.Equal("daily", afterMeta.Schedules.Single().ScheduleKind);
            Assert.Equal("04:00", afterMeta.Schedules.Single().RunAt);

            // Turning a default-enabled plan off manually must persist across future EnsureBuiltInPlansAsync runs.
            AutomationPlan libScan = after.Single(p => p.PlanKey == AutomationSchedulerCore.LibraryScanPlanKey);
            Assert.True(libScan.IsEnabled);
            await store.SetPlanEnabledAsync(libScan.Id, false);
            await store.EnsureBuiltInPlansAsync();
            IReadOnlyList<AutomationPlan> afterUserDisable = await store.ReadPlansAsync();
            Assert.False(afterUserDisable.Single(p => p.PlanKey == AutomationSchedulerCore.LibraryScanPlanKey).IsEnabled);
        });
    }

    [Fact]
    public async Task RunScheduleNowAsync_ExecutesBuiltInScheduleAndRejectsCustomCheckPlan()
    {
        await WithFreshDatabaseAsync(async c =>
        {
            var store = new AutomationPlanStore(c.DataSource);
            await store.EnsureBuiltInPlansAsync();
            IReadOnlyList<AutomationPlan> plans = await store.ReadPlansAsync();
            AutomationPlan scanPlan = plans.Single(p => p.PlanKey == AutomationSchedulerCore.OrphanResourceScanPlanKey);
            AutomationSchedule scanSchedule = scanPlan.Schedules.Single();

            var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var scheduler = new UnifiedAutomationScheduler(store);
            scheduler.RegisterHandler(scanSchedule.TaskType, (_, _, _) =>
            {
                tcs.TrySetResult(true);
                return Task.FromResult<long?>(null);
            });

            string occurrence = await scheduler.RunScheduleNowAsync(scanPlan.Id, scanSchedule.Id);
            Assert.StartsWith("manual:", occurrence);
            Assert.True(await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5)));

            // Wait for background run completion & lease release before temp DB cleanup
            DateTime deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                if (await store.TryAcquireLeaseAsync(scanPlan.Id, scanSchedule.Id, "test-verify", TimeSpan.FromSeconds(1)))
                {
                    await store.ReleaseLeaseAsync(scanSchedule.Id, "test-verify");
                    break;
                }
                await Task.Delay(25);
            }

            await Execute(c, "INSERT INTO AutomationPlans(Id, PlanKey, Name, TaskType, IsBuiltIn, IsEnabled, SortOrder, PayloadJson, CreatedAt, UpdatedAt) VALUES(999, 'custom_legacy', 'Custom', 'CustomCheck', 0, 1, 99, '{}', datetime('now'), datetime('now'))");
            await Execute(c, "INSERT INTO AutomationPlanSchedules(Id, PlanId, ScheduleKey, Name, TaskType, IsEnabled, ScheduleKind, DaysOfWeekMask, PayloadJson, SortOrder, CreatedAt, UpdatedAt) VALUES(999, 999, 'default', 'Custom', 'CustomCheck', 1, 'manual', 127, '{}', 0, datetime('now'), datetime('now'))");
            await Assert.ThrowsAsync<ArgumentException>(() => scheduler.RunScheduleNowAsync(999, 999));
        });
    }

    private static async Task WithFreshDatabaseAsync(Func<SqliteConnection, Task> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-automation-contract-tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { await DatabaseUpgradeRunner.InitializeFreshAsync(root); await using var c = new SqliteConnection($"Data Source={Path.Combine(root, "data", "LocalMediaManager.db")}"); await c.OpenAsync(); await Execute(c, "PRAGMA foreign_keys=ON"); await action(c); }
        finally { SqliteConnection.ClearAllPools(); if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
    private static async Task Execute(SqliteConnection c, string sql)
    { await using var q = c.CreateCommand(); q.CommandText = sql; await q.ExecuteNonQueryAsync(); }
    private static async Task<long> ScalarLong(SqliteConnection c, string sql, params (string Name, object Value)[] parameters)
    { await using var q = c.CreateCommand(); q.CommandText = sql; foreach ((string name, object value) in parameters) q.Parameters.AddWithValue(name, value); return Convert.ToInt64(await q.ExecuteScalarAsync()); }
    private static async Task<string?> ScalarText(SqliteConnection c, string sql, params (string Name, object Value)[] parameters)
    { await using var q = c.CreateCommand(); q.CommandText = sql; foreach ((string name, object value) in parameters) q.Parameters.AddWithValue(name, value); return Convert.ToString(await q.ExecuteScalarAsync()); }
}

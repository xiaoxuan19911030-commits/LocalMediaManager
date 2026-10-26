using LocalMediaManager.Bridge;
using Microsoft.Data.Sqlite;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class LibraryScanAutomationHandlerTests : IAsyncLifetime
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "lmm-automation-scan-tests", Guid.NewGuid().ToString("N"));
    private string Database => Path.Combine(root, "test.db");
    private string MediaRoot => Path.Combine(root, "media");

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(MediaRoot);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        foreach (string file in new[] {
            "0001_InitialSchema.sql", "0003_UserStateAuditAndRatingMemory.sql", "0004_LibraryScanWorkflow.sql",
            "0005_MetadataSyncWorkflow.sql", "0006_ImageAssetWorkflow.sql", "0007_NfoWorkflow.sql",
            "0008_FileOrganizerWorkflow.sql", "0009_PlaybackSettings.sql", "0010_DeletedMovieRatings.sql",
            "0015_LibraryTypesAndLocalMedia.sql", "0019_LibrarySourceAvailability.sql", "0020_MediaFileIdentity.sql",
            "0027_TaskHistoryDismissals.sql", "0030_AutomationPlans.sql" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "migrations", file));
            await command.ExecuteNonQueryAsync();
        }
    }

    public Task DisposeAsync()
    {
        try { Directory.Delete(root, recursive: true); } catch { /* isolated test cleanup */ }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task EnqueuesIncrementalScanWithoutMetadataSync()
    {
        var libraries = new LibraryWorkflowService(Database);
        LibraryMutationResult library = await libraries.CreateLibraryAsync(
            new("自动扫描测试", null, true, [new(MediaRoot)], nameof(LibraryType.Local)));
        AutomationPlan plan = await ReadPlanAsync("library_scan");
        AutomationSchedule schedule = plan.Schedules.Single(s => s.ScheduleKey == "incremental");

        long? taskId = await new LibraryScanAutomationHandler(Database, libraries).HandleAsync(plan, schedule);

        Assert.NotNull(taskId);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PayloadJson FROM Tasks WHERE Id=$id";
        command.Parameters.AddWithValue("$id", taskId!.Value);
        string payload = (string)(await command.ExecuteScalarAsync())!;
        Assert.Contains("\"FullScan\":false", payload, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"AutoSync\":false", payload, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(library.Id, await ScalarAsync(connection, "SELECT json_extract(PayloadJson,'$.LibraryId') FROM Tasks WHERE Id=$id", ("$id", taskId.Value)));
    }

    [Fact]
    public async Task DoesNotReportSuccessWhenNoEnabledLibraryExists()
    {
        var libraries = new LibraryWorkflowService(Database);
        AutomationPlan plan = await ReadPlanAsync("library_scan");
        AutomationSchedule schedule = plan.Schedules.Single(s => s.ScheduleKey == "full");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new LibraryScanAutomationHandler(Database, libraries).HandleAsync(plan, schedule));
    }

    [Fact]
    public async Task EnqueuesFullScanForTheFullChildSchedule()
    {
        var libraries = new LibraryWorkflowService(Database);
        await libraries.CreateLibraryAsync(new(
            "全库扫描测试", null, true, [new(MediaRoot)], nameof(LibraryType.Local)));
        AutomationPlan plan = await ReadPlanAsync("library_scan");
        AutomationSchedule schedule = plan.Schedules.Single(s => s.ScheduleKey == "full");

        long? taskId = await new LibraryScanAutomationHandler(Database, libraries).HandleAsync(plan, schedule);

        Assert.NotNull(taskId);
        await using var connection = new SqliteConnection($"Data Source={Database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT PayloadJson FROM Tasks WHERE Id=$id";
        command.Parameters.AddWithValue("$id", taskId!.Value);
        string payload = (string)(await command.ExecuteScalarAsync())!;
        Assert.Contains("\"FullScan\":true", payload, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"AutoSync\":false", payload, StringComparison.OrdinalIgnoreCase);
    }

    private async Task<AutomationPlan> ReadPlanAsync(string key)
    {
        var store = new AutomationPlanStore(Database);
        return (await store.ReadPlansAsync()).Single(p => p.PlanKey == key);
    }

    private static async Task<long> ScalarAsync(SqliteConnection connection, string sql, params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach ((string name, object value) in parameters) command.Parameters.AddWithValue(name, value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}

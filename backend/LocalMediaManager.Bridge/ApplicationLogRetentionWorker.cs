using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed class ApplicationLogRetentionWorker(
    LogMaintenanceService logs, string databasePath, ILogger<ApplicationLogRetentionWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Keep startup and foreground requests free of maintenance I/O.
        try { await Task.Delay(TimeSpan.FromMinutes(10), stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                int retentionDays = await ReadRetentionDaysAsync(stoppingToken);
                LogCleanupResult result = logs.CleanupExpired(retentionDays);
                if (result.DeletedFiles > 0 || result.FailedFiles > 0)
                    logger.LogInformation("Application log retention: removed {Removed} files ({Bytes} bytes), failures {Failures}.",
                        result.DeletedFiles, result.FreedBytes, result.FailedFiles);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error)
            {
                logger.LogWarning(error, "Application log retention failed; retrying on the next daily pass.");
            }

            try
            {
                int abandonedUploads = ImageUploadStaging.CleanupAbandonedUploads();
                if (abandonedUploads > 0)
                    logger.LogInformation("Removed {Count} abandoned image upload temporary files.", abandonedUploads);
            }
            catch (Exception error)
            {
                logger.LogWarning(error, "Abandoned image upload cleanup failed; retrying on the next daily pass.");
            }

            try { await Task.Delay(TimeSpan.FromDays(1), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    private async Task<int> ReadRetentionDaysAsync(CancellationToken token)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private
        }.ToString());
        await connection.OpenAsync(token);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT ValueJson FROM AppSettings WHERE Key='system.logRetentionDays'";
        string? json = (await command.ExecuteScalarAsync(token))?.ToString();
        int days = string.IsNullOrWhiteSpace(json) ? 30 : JsonSerializer.Deserialize<int>(json);
        return LogMaintenanceService.NormalizeRetentionDays(days);
    }
}

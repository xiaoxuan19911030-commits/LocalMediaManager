using System.Collections.Concurrent;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace LocalMediaManager.Bridge;

public sealed record BufferedMetadataResult(
    long TaskId, SyncMovie Movie, ProviderMetadata Metadata, PreparedFiles Files,
    bool Overwrite, string BaseUpdatedAt);

/// <summary>
/// Durable, bounded hand-off for completed background metadata work. Only this
/// service writes BackgroundBuffer.db; applying a result is serialized by MainWriter.
/// </summary>
public sealed class MetadataBackgroundBufferService : BackgroundService
{
    internal static Action<string>? TestEventSink { get; set; }
    internal static bool DiagnosticsEnabled { get; set; }
    private const int Capacity = 64;
    private readonly string bufferPath;
    private readonly MetadataWriteService writer;
    private readonly MainWriter mainWriter;
    private readonly Channel<string> queue = Channel.CreateBounded<string>(new BoundedChannelOptions(Capacity) {
        FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = false,
    });
    private readonly ConcurrentDictionary<string, TaskCompletionSource<string>> completions = new();

    public MetadataBackgroundBufferService(string databasePath, MetadataWriteService writer, MainWriter mainWriter)
    {
        string directory = Path.GetDirectoryName(databasePath) ?? throw new InvalidOperationException("Database directory is unavailable.");
        bufferPath = Path.Combine(directory, "BackgroundBuffer.db");
        this.writer = writer;
        this.mainWriter = mainWriter;
    }

    public int PendingCount => queue.Reader.Count;

    public async Task<string> EnqueueAndWaitAsync(BufferedMetadataResult result, CancellationToken token)
    {
        string id = $"{result.TaskId}:{Guid.NewGuid():N}";
        var completion = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        completions[id] = completion;
        try
        {
            pendingResults[id] = result;
            await queue.Writer.WriteAsync(id, token);
            return await completion.Task.WaitAsync(token);
        }
        finally { completions.TryRemove(id, out _); }
    }

    private readonly ConcurrentDictionary<string, BufferedMetadataResult> pendingResults = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await InitializeAsync(stoppingToken);
        foreach (string id in await ReadPendingIdsAsync(stoppingToken))
            await queue.Writer.WriteAsync(id, stoppingToken);

        await foreach (string id in queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                BufferedMetadataResult result = pendingResults.TryGetValue(id, out BufferedMetadataResult? memory)
                    ? memory
                    : await ReadPendingAsync(id, stoppingToken) ?? throw new InvalidOperationException("Buffered metadata result is missing.");
                await PersistAsync(id, result, stoppingToken);
                Emit($"MAINWRITER_WAIT taskId={result.TaskId} timestamp={DateTimeOffset.UtcNow:O}");
                string summary = await mainWriter.ExecuteBackgroundAsync(ct => writer.ApplyAsync(
                    result.TaskId, result.Movie, result.Metadata, result.Files, result.Overwrite, ct), stoppingToken,
                    $"buffer-task-{result.TaskId}");
                Emit($"MAINWRITER_TX taskId={result.TaskId} timestamp={DateTimeOffset.UtcNow:O}");
                await DeleteAsync(id, stoppingToken);
                pendingResults.TryRemove(id, out _);
                if (completions.TryRemove(id, out TaskCompletionSource<string>? completion)) completion.TrySetResult(summary);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception error)
            {
                if (completions.TryRemove(id, out TaskCompletionSource<string>? completion)) completion.TrySetException(error);
                // Keep the durable row for the next process start; do not spin on
                // a busy/erroring database in the foreground path.
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    private async Task InitializeAsync(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(bufferPath)!);
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE IF NOT EXISTS PendingResults (Id TEXT PRIMARY KEY, TaskId INTEGER NOT NULL, PayloadJson TEXT NOT NULL, CreatedAt TEXT NOT NULL);";
        await command.ExecuteNonQueryAsync(token);
    }

    private async Task PersistAsync(string id, BufferedMetadataResult result, CancellationToken token)
    {
        DateTimeOffset started = DateTimeOffset.UtcNow;
        Emit($"BUFFER_INSERT_START id={id} taskId={result.TaskId}");
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO PendingResults(Id,TaskId,PayloadJson,CreatedAt) VALUES($id,$task,$payload,$at)";
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$task", result.TaskId);
        command.Parameters.AddWithValue("$payload", JsonSerializer.Serialize(result));
        command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("O"));
        await command.ExecuteNonQueryAsync(token);
        Emit($"BackgroundBuffer INSERT taskId={result.TaskId}");
        Emit($"BUFFER_INSERT_END id={id} taskId={result.TaskId} durationMs={(DateTimeOffset.UtcNow - started).TotalMilliseconds:F3}");
    }

    private async Task<string[]> ReadPendingIdsAsync(CancellationToken token)
    {
        if (!File.Exists(bufferPath)) return [];
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand(); command.CommandText = "SELECT Id FROM PendingResults ORDER BY CreatedAt";
        var ids = new List<string>(); await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token)) ids.Add(reader.GetString(0));
        return ids.ToArray();
    }

    private async Task<BufferedMetadataResult?> ReadPendingAsync(string id, CancellationToken token)
    {
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand(); command.CommandText = "SELECT PayloadJson FROM PendingResults WHERE Id=$id"; command.Parameters.AddWithValue("$id", id);
        string? json = (await command.ExecuteScalarAsync(token))?.ToString();
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<BufferedMetadataResult>(json);
    }

    private async Task DeleteAsync(string id, CancellationToken token)
    {
        DateTimeOffset started = DateTimeOffset.UtcNow;
        Emit($"BUFFER_DELETE_START id={id}");
        await using var connection = await OpenAsync(token);
        await using var command = connection.CreateCommand(); command.CommandText = "DELETE FROM PendingResults WHERE Id=$id"; command.Parameters.AddWithValue("$id", id); await command.ExecuteNonQueryAsync(token); Emit($"BackgroundBuffer DELETE id={id}");
        Emit($"BUFFER_DELETE_END id={id} durationMs={(DateTimeOffset.UtcNow - started).TotalMilliseconds:F3}");
    }

    private static void Emit(string message)
    {
        if (!DiagnosticsEnabled) return;
        try { TestEventSink?.Invoke(message); } catch { /* diagnostics must never affect durable buffering */ }
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken token)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = bufferPath, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private }.ToString());
        await connection.OpenAsync(token);
        SqliteLockDiagnostics.AttachConnection(connection, "MetadataBackgroundBuffer", "write");
        await using var pragma = connection.CreateCommand(); pragma.CommandText = "PRAGMA busy_timeout=250;"; await pragma.ExecuteNonQueryAsync(token);
        return connection;
    }
}

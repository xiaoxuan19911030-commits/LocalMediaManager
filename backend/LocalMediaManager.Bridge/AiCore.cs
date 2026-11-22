using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.ML.OnnxRuntime;

namespace LocalMediaManager.Bridge;

public interface IAiModel
{
    string Id { get; }
    string Version { get; }
    string RelativeResourcePath { get; }
}

public sealed record AiModel(string Id, string Version, string RelativeResourcePath) : IAiModel;
public sealed record AiFaceValidationCommand(IReadOnlyList<string>? ImagePaths);

public sealed class AiModelRegistry
{
    public static readonly AiModel YuNetFaceDetector = new("face-detection-yunet", "2023mar", Path.Combine("AppResources", "AI", "Models", "face_detection_yunet_2023mar.onnx"));
    public static readonly AiModel PersonDetector = new("person-detection-ssd-mobilenet", "v1-12-int8", Path.Combine("models", "ssd_mobilenet_v1_12-int8.onnx"));
    private readonly IReadOnlyDictionary<string, IAiModel> models = new Dictionary<string, IAiModel>(StringComparer.OrdinalIgnoreCase) {
        [YuNetFaceDetector.Id] = YuNetFaceDetector,
        [PersonDetector.Id] = PersonDetector,
    };

    public AiModelRegistry(string? modelRoot = null)
    {
        string configured = modelRoot ?? Environment.GetEnvironmentVariable("LMM_MODEL_ROOT") ?? AppContext.BaseDirectory;
        ModelRoot = Path.GetFullPath(configured);
    }

    public string ModelRoot { get; }
    public IReadOnlyCollection<IAiModel> Models => models.Values.ToArray();

    public IAiModel GetRequired(string id) => models.TryGetValue(id, out IAiModel? model) ? model : throw new KeyNotFoundException($"AI model is not registered: {id}");
    public string GetRequiredPath(string id)
    {
        string relativePath = GetRequired(id).RelativeResourcePath;
        // fnOS mounts the model directory itself at /models. The person
        // detector resource is declared as models/<file> for the application
        // output layout, so joining it verbatim would probe /models/models/<file>.
        if (string.Equals(new DirectoryInfo(ModelRoot).Name, "models", StringComparison.OrdinalIgnoreCase)
            && relativePath.StartsWith("models" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            relativePath = relativePath[("models" + Path.DirectorySeparatorChar).Length..];
        string configuredPath = Path.Combine(ModelRoot, relativePath);
        // YuNet is shipped inside the application image while /models is a
        // read-only mount for the external SSD model. If that mount does not
        // contain the bundled resource, use the packaged copy instead.
        if (string.Equals(new DirectoryInfo(ModelRoot).Name, "models", StringComparison.OrdinalIgnoreCase)
            && !File.Exists(configuredPath))
        {
            string bundledPath = Path.Combine(AppContext.BaseDirectory, relativePath);
            if (File.Exists(bundledPath)) return bundledPath;
            string bundledModelsPath = Path.Combine(AppContext.BaseDirectory, "models", Path.GetFileName(relativePath));
            if (File.Exists(bundledModelsPath)) return bundledModelsPath;
        }
        return configuredPath;
    }
}

public sealed class AiModelSessionManager(AiModelRegistry registry) : IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<InferenceSession>> sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> unavailable = new(StringComparer.OrdinalIgnoreCase);
    private int createdSessionCount;
    private long loadAttemptCount;

    public InferenceSession GetRequiredSession(string modelId) => TryGetSession(modelId)
        ?? throw new FileNotFoundException($"AI model is unavailable: {modelId}");

    public InferenceSession? TryGetSession(string modelId)
    {
        IAiModel model = registry.GetRequired(modelId);
        string path = registry.GetRequiredPath(modelId);
        string fingerprint = ModelFingerprint(path);
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "YuNet", "YUNET_MODEL_PROBE", 0, "Started",
            null, new Dictionary<string, object?> { ["modelId"] = modelId, ["fingerprint"] = fingerprint });
        if (unavailable.TryGetValue(modelId, out string? previous) && string.Equals(previous, fingerprint, StringComparison.Ordinal)) {
            PerformanceDiagnosticsRuntime.Service?.Record("Image", "YuNet", "YUNET_UNAVAILABLE_CACHE_HIT", 0, "Fallback",
                null, new Dictionary<string, object?> { ["modelId"] = modelId });
            return null;
        }
        unavailable.TryRemove(modelId, out _);
        Interlocked.Increment(ref loadAttemptCount);
        PerformanceDiagnosticsRuntime.Service?.Record("Image", "YuNet", "YUNET_LOAD_ATTEMPT", 0, "Started",
            null, new Dictionary<string, object?> { ["modelId"] = modelId, ["fingerprint"] = fingerprint });
        Lazy<InferenceSession> lazy = sessions.GetOrAdd(modelId, id => new Lazy<InferenceSession>(() => {
        IAiModel model = registry.GetRequired(id);
        string path = registry.GetRequiredPath(id);
        if (!File.Exists(path)) throw new FileNotFoundException($"AI model is unavailable: {model.Id}", path);
        var session = new InferenceSession(path, new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 });
        Interlocked.Increment(ref createdSessionCount);
        Console.WriteLine($"AI model session initialized: id={model.Id}, version={model.Version}");
        return session;
        }, LazyThreadSafetyMode.ExecutionAndPublication));
        try { return lazy.Value; }
        catch (FileNotFoundException) when (!File.Exists(path)) {
            sessions.TryRemove(modelId, out _);
            unavailable[modelId] = fingerprint;
            return null;
        }
    }

    private static string ModelFingerprint(string path)
    {
        try {
            FileInfo file = new(path);
            return file.Exists ? $"{file.Length}:{file.LastWriteTimeUtc.Ticks}" : "missing";
        } catch { return "unavailable"; }
    }

    public int CreatedSessionCount => Volatile.Read(ref createdSessionCount);
    public int ActiveSessionCount => sessions.Values.Count(session => session.IsValueCreated);
    public long LoadAttemptCount => Interlocked.Read(ref loadAttemptCount);

    public void Dispose() { foreach (Lazy<InferenceSession> session in sessions.Values) if (session.IsValueCreated) session.Value.Dispose(); }
}

public sealed class AiInferenceQueue : IDisposable
{
    private readonly SemaphoreSlim slots = new(2, 2);
    private int activeCount;
    private int maximumObservedConcurrency;
    private long executionCount;

    public int ActiveCount => Volatile.Read(ref activeCount);
    public int MaximumObservedConcurrency => Volatile.Read(ref maximumObservedConcurrency);
    public long ExecutionCount => Interlocked.Read(ref executionCount);

    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken token = default)
    {
        await slots.WaitAsync(token);
        int active = Interlocked.Increment(ref activeCount);
        UpdateMaximum(active);
        Interlocked.Increment(ref executionCount);
        try { return await work(token); }
        finally { Interlocked.Decrement(ref activeCount); slots.Release(); }
    }

    private void UpdateMaximum(int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref maximumObservedConcurrency))
            && Interlocked.CompareExchange(ref maximumObservedConcurrency, value, current) != current) { }
    }

    public void Dispose() => slots.Dispose();
}

public sealed class AiResultCache(string dataRoot)
{
    private readonly string root = Path.Combine(dataRoot, "AI", "Cache");
    public async Task<T?> ReadAsync<T>(string key, CancellationToken token = default)
    {
        string path = Path.Combine(root, Hash(key) + ".json");
        if (!File.Exists(path)) return default;
        await using FileStream stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<T>(stream, cancellationToken: token);
    }
    public async Task WriteAsync<T>(string key, T value, CancellationToken token = default)
    {
        Directory.CreateDirectory(root);
        string path = Path.Combine(root, Hash(key) + ".json");
        string temp = path + $".{Guid.NewGuid():N}.tmp";
        try {
            await using (FileStream stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, value, cancellationToken: token);
            File.Move(temp, path, true);
        } catch {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { }
            throw;
        }
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

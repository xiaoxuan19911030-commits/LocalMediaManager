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
    public string GetRequiredPath(string id) => Path.Combine(ModelRoot, GetRequired(id).RelativeResourcePath);
}

public sealed class AiModelSessionManager(AiModelRegistry registry) : IDisposable
{
    private readonly ConcurrentDictionary<string, Lazy<InferenceSession>> sessions = new(StringComparer.OrdinalIgnoreCase);
    private int createdSessionCount;

    public InferenceSession GetRequiredSession(string modelId) => sessions.GetOrAdd(modelId, id => new Lazy<InferenceSession>(() => {
        IAiModel model = registry.GetRequired(id);
        string path = registry.GetRequiredPath(id);
        if (!File.Exists(path)) throw new FileNotFoundException($"AI model is unavailable: {model.Id}", path);
        var session = new InferenceSession(path, new Microsoft.ML.OnnxRuntime.SessionOptions { IntraOpNumThreads = 1, InterOpNumThreads = 1 });
        Interlocked.Increment(ref createdSessionCount);
        Console.WriteLine($"AI model session initialized: id={model.Id}, version={model.Version}");
        return session;
    }, LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    public int CreatedSessionCount => Volatile.Read(ref createdSessionCount);
    public int ActiveSessionCount => sessions.Values.Count(session => session.IsValueCreated);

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
        string temp = path + ".tmp";
        await using (FileStream stream = File.Create(temp)) await JsonSerializer.SerializeAsync(stream, value, cancellationToken: token);
        File.Move(temp, path, true);
    }
    public static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

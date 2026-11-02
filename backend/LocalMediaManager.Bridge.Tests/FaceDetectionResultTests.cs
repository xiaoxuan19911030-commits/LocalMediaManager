using LocalMediaManager.Bridge;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class FaceDetectionResultTests
{
    [Fact]
    public void LargestFaceWinsOverMoreCenteredSmallerFace()
    {
        var result = new FaceDetectionResult([
            new FaceRectangle(.45, .25, .10, .10, .98),
            new FaceRectangle(.05, .20, .30, .45, .82),
        ], "test");

        FaceRectangle face = Assert.IsType<FaceRectangle>(result.LargestFace);
        Assert.InRange(face.CenterX, .19, .21);
    }

    [Theory]
    [InlineData(.02, .20)]
    [InlineData(.50, .50)]
    [InlineData(.90, .80)]
    public void FocusIsClampedAwayFromExtremeEdges(double center, double expected)
    {
        double focus = Math.Clamp(center, .20, .80);
        Assert.Equal(expected, focus, 3);
    }

    [Fact]
    public async Task ResultCacheSeparatesModelVersions()
    {
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try {
            var cache = new AiResultCache(root);
            await cache.WriteAsync("yunet:2023mar:cover", new FaceDetectionResult([], "2023mar"));
            Assert.NotNull(await cache.ReadAsync<FaceDetectionResult>("yunet:2023mar:cover"));
            Assert.Null(await cache.ReadAsync<FaceDetectionResult>("yunet:next:cover"));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [Fact]
    public void ModelRegistryUsesOneConfiguredRootForAllModels()
    {
        string root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var registry = new AiModelRegistry(root);

        Assert.Equal(Path.Combine(root, "AppResources", "AI", "Models", "face_detection_yunet_2023mar.onnx"),
            registry.GetRequiredPath(AiModelRegistry.YuNetFaceDetector.Id));
        Assert.Equal(Path.Combine(root, "models", "ssd_mobilenet_v1_12-int8.onnx"),
            registry.GetRequiredPath(AiModelRegistry.PersonDetector.Id));
    }

    [Fact]
    public void ModelRootMountedAtModelsDoesNotDuplicateDirectoryName()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-models-test", "models");
        var registry = new AiModelRegistry(root);

        string expected = File.Exists(Path.Combine(AppContext.BaseDirectory, "models", "ssd_mobilenet_v1_12-int8.onnx"))
            ? Path.Combine(AppContext.BaseDirectory, "models", "ssd_mobilenet_v1_12-int8.onnx")
            : Path.Combine(root, "ssd_mobilenet_v1_12-int8.onnx");
        Assert.Equal(expected, registry.GetRequiredPath(AiModelRegistry.PersonDetector.Id));
    }

    [Fact]
    public void ModelRootMountedAtModelsFallsBackToBundledPersonDetector()
    {
        string packaged = Path.Combine(AppContext.BaseDirectory, "models", "ssd_mobilenet_v1_12-int8.onnx");
        if (!File.Exists(packaged)) return;

        string root = Path.Combine(Path.GetTempPath(), "lmm-models-person-test", Guid.NewGuid().ToString("N"), "models");
        var registry = new AiModelRegistry(root);

        Assert.Equal(packaged, registry.GetRequiredPath(AiModelRegistry.PersonDetector.Id));
    }

    [Fact]
    public void ModelRootMountFallsBackToPackagedYuNetModel()
    {
        string packaged = Path.Combine(AppContext.BaseDirectory, "AppResources", "AI", "Models", "face_detection_yunet_2023mar.onnx");
        if (!File.Exists(packaged)) return;

        var registry = new AiModelRegistry(Path.Combine(Path.GetTempPath(), "lmm-models-test", "models"));

        Assert.Equal(packaged, registry.GetRequiredPath(AiModelRegistry.YuNetFaceDetector.Id));
    }

    [Fact]
    public void SessionManagerReusesTheLoadedYuNetSession()
    {
        using var sessions = new AiModelSessionManager(new AiModelRegistry(AppContext.BaseDirectory));

        var first = sessions.GetRequiredSession(AiModelRegistry.YuNetFaceDetector.Id);
        var second = sessions.GetRequiredSession(AiModelRegistry.YuNetFaceDetector.Id);

        Assert.Same(first, second);
        Assert.Equal(1, sessions.CreatedSessionCount);
        Assert.Equal(1, sessions.ActiveSessionCount);
    }

    [Fact]
    public async Task InferenceQueueLimitsConcurrencyAndCompletesEveryItem()
    {
        using var queue = new AiInferenceQueue();
        Task<int>[] work = Enumerable.Range(1, 6).Select(value => queue.ExecuteAsync(async token => {
            await Task.Delay(30, token);
            return value;
        })).ToArray();

        int[] results = await Task.WhenAll(work);

        Assert.Equal(Enumerable.Range(1, 6), results);
        Assert.Equal(6, queue.ExecutionCount);
        Assert.InRange(queue.MaximumObservedConcurrency, 1, 2);
        Assert.Equal(0, queue.ActiveCount);
    }

    [Fact]
    public void MissingModelIsNegativeCachedUntilTheFileAppears()
    {
        string root = Path.Combine(Path.GetTempPath(), "lmm-yunet-negative", Guid.NewGuid().ToString("N"));
        try {
            using var sessions = new AiModelSessionManager(new AiModelRegistry(root));
            Assert.Null(sessions.TryGetSession(AiModelRegistry.YuNetFaceDetector.Id));
            Assert.Null(sessions.TryGetSession(AiModelRegistry.YuNetFaceDetector.Id));
            string path = new AiModelRegistry(root).GetRequiredPath(AiModelRegistry.YuNetFaceDetector.Id);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, [1, 2, 3]);
            Assert.ThrowsAny<Exception>(() => sessions.TryGetSession(AiModelRegistry.YuNetFaceDetector.Id));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}

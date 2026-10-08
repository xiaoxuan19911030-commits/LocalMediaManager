using System.Diagnostics;

namespace LocalMediaManager.PerformanceHarness;

public sealed class FakeProvider
{
    private readonly ProviderProfile profile;
    private readonly TimelineWriter timeline;

    public FakeProvider(ProviderProfile profile, TimelineWriter timeline)
    {
        this.profile = profile;
        this.timeline = timeline;
    }

    public Task<ProviderResponse> SearchAsync(string runId, string operationId, string movieId, CancellationToken cancellationToken)
        => ExecuteAsync(runId, operationId, movieId, "Provider.Search", cancellationToken);

    public Task<ProviderResponse> DetailAsync(string runId, string operationId, string movieId, CancellationToken cancellationToken)
        => ExecuteAsync(runId, operationId, movieId, "Provider.Detail", cancellationToken);

    private async Task<ProviderResponse> ExecuteAsync(string runId, string operationId, string movieId, string stage, CancellationToken cancellationToken)
    {
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Provider", stage, "start", null, 0, null, null));
            await Task.Delay(profile.DelayMs, cancellationToken).ConfigureAwait(false);
            string scenario = profile.Scenario.ToLowerInvariant();
            if (scenario == "timeout")
            {
                await Task.Delay(profile.TimeoutMs + 25, cancellationToken).ConfigureAwait(false);
                throw new TimeoutException("FAKE_PROVIDER_TIMEOUT");
            }
            if (scenario is "failure" or "500") throw new InvalidOperationException("FAKE_PROVIDER_FAILURE");
            if (scenario is "429" or "rate-limit") throw new InvalidOperationException("FAKE_PROVIDER_429");
            if (scenario is "fallback")
            {
                timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Provider", stage, "fallback", timer.Elapsed.TotalMilliseconds, 0, false, "FAKE_PROVIDER_PRIMARY_FAILED"));
            }
            ProviderResponse response = new(operationId, movieId, stage, $"Synthetic Title {movieId}", true);
            timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Provider", stage, "complete", timer.Elapsed.TotalMilliseconds, 0, true, null));
            return response;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            string errorType = error.Message.StartsWith("FAKE_PROVIDER_", StringComparison.Ordinal) ? error.Message : error.GetType().Name;
            timeline.Write(new(DateTimeOffset.UtcNow, runId, operationId, "Provider", stage, "error", timer.Elapsed.TotalMilliseconds, 0, false, errorType));
            throw;
        }
    }
}

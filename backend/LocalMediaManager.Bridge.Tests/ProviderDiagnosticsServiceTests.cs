using LocalMediaManager.Bridge;
using System.Text.Json;
using Xunit;

namespace LocalMediaManager.Bridge.Tests;

public sealed class ProviderDiagnosticsServiceTests
{
    [Fact]
    public void MdcNgReachabilityAdviceDoesNotBecomeConfigurationError()
    {
        var result = new ProviderConnectionResult(false, "MDC-NG",
            "MDC-NG is not reachable. Check service URL and API URL.", 4);

        Assert.Equal("Unavailable", ProviderDiagnosticsService.ReadinessStatus(result));
    }

    [Fact]
    public void InvalidUrlRemainsConfigurationError()
    {
        var result = new ProviderConnectionResult(false, "MDC-NG", "Invalid URL in Provider settings.", 0);

        Assert.Equal("ConfigurationError", ProviderDiagnosticsService.ReadinessStatus(result));
    }

    [Fact]
    public void ItemSpecificContentFailuresDoNotQuarantineWholeProvider()
    {
        Assert.False(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new JsonException("Only this movie returned invalid JSON.")));
        Assert.False(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new InvalidOperationException("Amane 返回的番号与影片不匹配。")));
        Assert.False(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new TimeoutException("Amane 远端任务等待超时。")));
        Assert.False(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new InvalidOperationException("This movie has a network field mismatch.")));
        Assert.False(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new ArgumentException("Invalid movie code.")));
    }

    [Fact]
    public void SourceWideConnectionFailureStillQuarantinesProvider()
    {
        Assert.True(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new HttpRequestException("connection refused")));
        Assert.True(ProviderDiagnosticsService.ShouldQuarantineRuntimeFailure(
            new HttpRequestException("HTTP 429 Too Many Requests")));
    }
}

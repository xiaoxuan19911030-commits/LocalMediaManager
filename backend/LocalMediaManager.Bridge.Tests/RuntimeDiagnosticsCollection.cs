using Xunit;

namespace LocalMediaManager.Bridge.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class RuntimeDiagnosticsCollection
{
    public const string Name = "Runtime diagnostics shared state";
}

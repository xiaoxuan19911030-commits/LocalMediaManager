using System.Collections.Concurrent;
using System.Diagnostics;

namespace LocalMediaManager.Bridge;

/// <summary>Harness-only timing for database writer scopes and metadata write stages.</summary>
internal static class WriterDiagnostics
{
    private static readonly ConcurrentDictionary<long, Scope> Active = new();
    private static readonly ConcurrentQueue<CompletedScope> Completed = new();
    private static long nextScopeId;

    internal static bool Enabled { get; set; }
    internal static Action<string>? Sink { get; set; }

    internal static void EmitEvent(string eventName, string operationId, params (string Name, object? Value)[] fields)
    {
        if (!Enabled) return;
        string suffix = string.Join(' ', fields.Select(field => $"{field.Name}={Safe(field.Value?.ToString())}"));
        Emit($"{eventName} operationId={Safe(operationId)}{(suffix.Length == 0 ? string.Empty : " " + suffix)}");
    }

    internal static Scope BeginScope(string writerType, string? operationId, string category)
    {
        if (!Enabled) return Scope.Empty;
        Scope scope = new(Interlocked.Increment(ref nextScopeId), writerType, operationId, category, isStage: false);
        Active[scope.ScopeId] = scope;
        Emit($"SQLITE_WRITE_SCOPE_START scopeId={scope.ScopeId} writerType={Safe(writerType)} operationId={Safe(operationId)} category={Safe(category)} startTicks={scope.StartTicks}");
        return scope;
    }

    internal static Scope BeginStage(string stage, string? operationId, string category = "MetadataWrite")
    {
        if (!Enabled) return Scope.Empty;
        Scope scope = new(Interlocked.Increment(ref nextScopeId), stage, operationId, category, isStage: true);
        Active[scope.ScopeId] = scope;
        Emit($"SQLITE_WRITE_SCOPE_START scopeId={scope.ScopeId} writerType={Safe(stage)} operationId={Safe(operationId)} category={Safe(category)} startTicks={scope.StartTicks}");
        return scope;
    }

    internal static OverlapSnapshot SnapshotOverlap(long ownScopeId, long startTicks, long endTicks)
    {
        if (!Enabled) return OverlapSnapshot.Empty;
        var types = new HashSet<string>(StringComparer.Ordinal);
        double durationMs = 0;
        foreach (Scope other in Active.Values)
        {
            if (other.ScopeId == ownScopeId || other.IsStage) continue;
            long otherEnd = Volatile.Read(ref other.EndTicks);
            if (otherEnd == 0) otherEnd = endTicks;
            long overlapStart = Math.Max(startTicks, other.StartTicks);
            long overlapEnd = Math.Min(endTicks, otherEnd);
            if (overlapEnd <= overlapStart) continue;
            types.Add(other.WriterType);
            durationMs = Math.Max(durationMs, Stopwatch.GetElapsedTime(overlapStart, overlapEnd).TotalMilliseconds);
        }
        foreach (CompletedScope other in Completed)
        {
            if (other.ScopeId == ownScopeId || other.IsStage) continue;
            long overlapStart = Math.Max(startTicks, other.StartTicks);
            long overlapEnd = Math.Min(endTicks, other.EndTicks);
            if (overlapEnd <= overlapStart) continue;
            types.Add(other.WriterType);
            durationMs = Math.Max(durationMs, Stopwatch.GetElapsedTime(overlapStart, overlapEnd).TotalMilliseconds);
        }
        return new(types.Count, string.Join('|', types.Order(StringComparer.Ordinal)), durationMs);
    }

    internal static WriterOverlapSnapshot SnapshotWriterOverlap(string writerType, long startTicks, long endTicks)
    {
        if (!Enabled) return WriterOverlapSnapshot.Empty;
        int overlapCount = 0;
        bool activeAtStart = false;
        double overlapMs = 0;
        double remainingMsAtStart = 0;
        foreach (Scope scope in Active.Values)
        {
            if (scope.IsStage || !scope.WriterType.Equals(writerType, StringComparison.Ordinal)) continue;
            long scopeEnd = Volatile.Read(ref scope.EndTicks);
            if (scopeEnd == 0) scopeEnd = endTicks;
            long overlapStart = Math.Max(startTicks, scope.StartTicks);
            long overlapEnd = Math.Min(endTicks, scopeEnd);
            if (overlapEnd <= overlapStart) continue;
            overlapCount++;
            overlapMs += Stopwatch.GetElapsedTime(overlapStart, overlapEnd).TotalMilliseconds;
            if (scope.StartTicks <= startTicks)
            {
                activeAtStart = true;
                remainingMsAtStart += Stopwatch.GetElapsedTime(startTicks, overlapEnd).TotalMilliseconds;
            }
        }
        foreach (CompletedScope scope in Completed)
        {
            if (scope.IsStage || !scope.WriterType.Equals(writerType, StringComparison.Ordinal)) continue;
            long overlapStart = Math.Max(startTicks, scope.StartTicks);
            long overlapEnd = Math.Min(endTicks, scope.EndTicks);
            if (overlapEnd <= overlapStart) continue;
            overlapCount++;
            overlapMs += Stopwatch.GetElapsedTime(overlapStart, overlapEnd).TotalMilliseconds;
            if (scope.StartTicks <= startTicks)
            {
                activeAtStart = true;
                remainingMsAtStart += Stopwatch.GetElapsedTime(startTicks, overlapEnd).TotalMilliseconds;
            }
        }
        return new(overlapCount, activeAtStart, overlapMs, remainingMsAtStart);
    }

    internal sealed class Scope : IDisposable
    {
        internal static readonly Scope Empty = new(0, "", null, "", isStage: false, isEmpty: true);
        private readonly bool isEmpty;
        private int disposed;
        internal Scope(long scopeId, string writerType, string? operationId, string category, bool isStage, bool isEmpty = false)
        {
            ScopeId = scopeId; WriterType = writerType; OperationId = operationId; Category = category; IsStage = isStage;
            this.isEmpty = isEmpty;
            StartTicks = isEmpty ? 0 : Stopwatch.GetTimestamp();
        }
        internal long ScopeId { get; }
        internal string WriterType { get; }
        internal string? OperationId { get; }
        internal string Category { get; }
        internal bool IsStage { get; }
        internal long StartTicks { get; }
        internal long EndTicks;

        public void Dispose()
        {
            if (isEmpty || Interlocked.Exchange(ref disposed, 1) != 0) return;
            EndTicks = Stopwatch.GetTimestamp();
            if (!Enabled) return;
            Active.TryRemove(ScopeId, out _);
            Completed.Enqueue(new(ScopeId, WriterType, OperationId, Category, IsStage, StartTicks, EndTicks));
            while (Completed.Count > 4096) Completed.TryDequeue(out _);
            Emit($"SQLITE_WRITE_SCOPE_END scopeId={ScopeId} writerType={Safe(WriterType)} operationId={Safe(OperationId)} category={Safe(Category)} durationMs={Stopwatch.GetElapsedTime(StartTicks, EndTicks).TotalMilliseconds:F3} endTicks={EndTicks}");
        }
    }

    internal readonly record struct OverlapSnapshot(int Count, string Types, double DurationMs)
    {
        internal static OverlapSnapshot Empty => new(0, "", 0);
    }

    internal readonly record struct WriterOverlapSnapshot(int Count, bool ActiveAtStart, double OverlapMs, double RemainingMsAtStart)
    {
        internal static WriterOverlapSnapshot Empty => new(0, false, 0, 0);
    }

    private readonly record struct CompletedScope(long ScopeId, string WriterType, string? OperationId, string Category, bool IsStage, long StartTicks, long EndTicks);

    private static string Safe(string? value) => string.IsNullOrWhiteSpace(value) ? "NOT_OBSERVABLE" : value.Replace(' ', '_');
    private static void Emit(string message)
    {
        try { Sink?.Invoke(message); } catch { /* diagnostics must never affect production writes */ }
    }
}

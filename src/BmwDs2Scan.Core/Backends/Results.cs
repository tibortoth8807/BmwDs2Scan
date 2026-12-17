using BmwDs2Scan.Modules;

namespace BmwDs2Scan.Backends;

public sealed record ResultField(string Name, string Value);

/// <summary>What a module says about itself (part number, hardware and software versions…).</summary>
/// <param name="Raw">The undecoded answer, hex, when the backend works at byte level.</param>
public sealed record IdentResult(ModuleDefinition Module, IReadOnlyList<ResultField> Fields, string? Raw);

public sealed record Fault(string Code, string Text, IReadOnlyList<ResultField> Details);

/// <param name="Decoded">False when only raw bytes are available (DS2 backend without module descriptions).</param>
public sealed record FaultReport(ModuleDefinition Module, IReadOnlyList<Fault> Faults, bool Decoded, string? Raw, string? Note);

public enum ModuleState { Answered, NoAnswer, Error }

public sealed record ScanResult(ModuleDefinition Module, ModuleState State, string Message);

/// <summary>
/// One way of talking to the car. <see cref="Ds2Backend"/> speaks the DS2 protocol itself and works everywhere but
/// returns raw bytes; <see cref="EdiabasBackend"/> uses EdiabasLib and the BMW module description files (.prg) for
/// decoded results, on Windows.
/// </summary>
public interface IDiagnosticBackend : IDisposable
{
    string Name { get; }
    Task<ScanResult> ProbeAsync(ModuleDefinition module, CancellationToken ct);
    Task<IdentResult> IdentAsync(ModuleDefinition module, CancellationToken ct);
    Task<FaultReport> ReadFaultsAsync(ModuleDefinition module, CancellationToken ct);
    /// <summary>Clears the fault memory. Callers must ask the user first.</summary>
    Task ClearFaultsAsync(ModuleDefinition module, CancellationToken ct);
}

public static class BackendExtensions
{
    /// <summary>Probes every module in turn (the K-line carries one conversation at a time).</summary>
    public static async Task<IReadOnlyList<ScanResult>> ScanAsync(this IDiagnosticBackend backend, IEnumerable<ModuleDefinition> modules,
        IProgress<ScanResult>? progress, CancellationToken ct)
    {
        var results = new List<ScanResult>();
        foreach (var m in modules)
        {
            ct.ThrowIfCancellationRequested();
            var r = await backend.ProbeAsync(m, ct);
            results.Add(r);
            progress?.Report(r);
        }
        return results;
    }
}

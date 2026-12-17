using System.Globalization;
using BmwDs2Scan.Backends;
using BmwDs2Scan.Modules;
using EdiabasLib;

namespace BmwDs2Scan.Ediabas;

/// <summary>
/// Decoded diagnostics through EdiabasLib, an open-source re-implementation of BMW's EDIABAS runtime, and the
/// module description files (.prg / .grp) from the user's own EDIABAS "Ecu" folder. Those files tell for every module
/// how to read its identification and fault memory and what each fault code means; they are BMW's and are not part
/// of this project.
/// <para>Jobs used: IDENT, FS_LESEN (read fault memory), FS_LOESCHEN (clear fault memory), the standard job names of
/// BMW's DS2 module descriptions.</para>
/// </summary>
public sealed class EdiabasBackend : IDiagnosticBackend
{
    private readonly EdiabasNet _ediabas;
    private readonly object _gate = new();

    /// <param name="comPort">e.g. "COM3": the virtual COM port of the FTDI adapter.</param>
    /// <param name="ecuFolder">Folder with the .prg and .grp files, e.g. C:\EDIABAS\Ecu.</param>
    public EdiabasBackend(string comPort, string ecuFolder)
    {
        if (!Directory.Exists(ecuFolder)) throw new DirectoryNotFoundException($"ECU folder not found: {ecuFolder}");
        if (Directory.GetFiles(ecuFolder, "*.prg").Length == 0 && Directory.GetFiles(ecuFolder, "*.grp").Length == 0)
            throw new FileNotFoundException($"No .prg or .grp files in {ecuFolder}.");

        var obd = new EdInterfaceObd
        {
            IfhName = "STD:OBD",
            ComPort = comPort,
            UnitName = "0",
            ApplicationName = "BmwDs2Scan",
        };
        _ediabas = new EdiabasNet { EdInterfaceClass = obd };
        _ediabas.SetConfigProperty("EcuPath", ecuFolder);
        ComPort = comPort;
        EcuFolder = ecuFolder;
    }

    public string ComPort { get; }
    public string EcuFolder { get; }
    public string Name => $"EDIABAS .prg ({ComPort})";

    public Task<ScanResult> ProbeAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        if (module.Sgbd is null) return new ScanResult(module, ModuleState.Error, "no .prg file name in the module list");
        try
        {
            var sets = Run(module, "IDENT");
            var variant = ResolvedVariant();
            return new ScanResult(module, ModuleState.Answered, variant is null ? "answered" : $"variant {variant}");
        }
        catch (Exception e) when (IsNoAnswer(e))
        {
            return new ScanResult(module, ModuleState.NoAnswer, "no answer");
        }
        catch (Exception e)
        {
            return new ScanResult(module, ModuleState.Error, Message(e));
        }
    }, ct);

    public Task<IdentResult> IdentAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        var sets = Run(module, "IDENT");
        var fields = new List<ResultField>();
        if (ResolvedVariant() is { } v) fields.Add(new("Description file (variant)", v));
        foreach (var set in sets.Skip(1))
            foreach (var (name, value) in set)
                if (name != "JOB_STATUS") fields.Add(new(name, Format(value)));
        return new IdentResult(module, fields, null);
    }, ct);

    public Task<FaultReport> ReadFaultsAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        var sets = Run(module, "FS_LESEN");
        var faults = new List<Fault>();
        foreach (var set in sets.Skip(1))
        {
            if (!set.ContainsKey("F_ORT_NR") && !set.ContainsKey("F_ORT_TEXT")) continue;
            var code = set.TryGetValue("F_ORT_NR", out var nr) ? Format(nr) : "?";
            var text = set.TryGetValue("F_ORT_TEXT", out var t) ? Format(t) : "";
            var details = set.Where(kv => kv.Key is not ("F_ORT_NR" or "F_ORT_TEXT" or "JOB_STATUS"))
                .Select(kv => new ResultField(kv.Key, Format(kv.Value))).ToList();
            faults.Add(new Fault(code, text, details));
        }
        return new FaultReport(module, faults, true, null, faults.Count == 0 ? "Fault memory is empty." : null);
    }, ct);

    public Task ClearFaultsAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() => Run(module, "FS_LOESCHEN"), ct);

    public void Dispose() => _ediabas.Dispose();

    /// <summary>Runs one job and returns its result sets (set 0 holds EDIABAS system results). Throws if JOB_STATUS is not OKAY.</summary>
    private List<Dictionary<string, object>> Run(ModuleDefinition module, string job)
    {
        if (module.Sgbd is null) throw new InvalidOperationException($"{module} has no .prg file name in the module list.");
        lock (_gate)
        {
            _ediabas.ResolveSgbdFile(module.Sgbd);
            _ediabas.ArgString = "";
            _ediabas.ExecuteJob(job);
            var sets = _ediabas.ResultSets
                .Select(s => s.ToDictionary(kv => kv.Key, kv => kv.Value.OpData, StringComparer.OrdinalIgnoreCase))
                .ToList();
            var status = sets.SelectMany(s => s).Where(kv => kv.Key == "JOB_STATUS").Select(kv => Format(kv.Value)).LastOrDefault();
            if (status is not null && status != "OKAY") throw new InvalidOperationException($"{module.Name}: {job} ended with {status}.");
            return sets;
        }
    }

    private string? ResolvedVariant()
    {
        try
        {
            var file = _ediabas.SgbdFileName;
            return string.IsNullOrEmpty(file) ? null : Path.GetFileNameWithoutExtension(file);
        }
        catch
        {
            return null;
        }
    }

    internal static string Format(object? value) => value switch
    {
        null => "",
        string s => s.Trim(),
        double d => d.ToString("0.###", CultureInfo.InvariantCulture),
        long l => l.ToString(CultureInfo.InvariantCulture),
        byte[] b => Convert.ToHexString(b),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    private static bool IsNoAnswer(Exception e) =>
        Message(e).Contains("IFH-0009", StringComparison.OrdinalIgnoreCase) // no response from control unit
        || Message(e).Contains("IFH_0009", StringComparison.OrdinalIgnoreCase);

    private static string Message(Exception e) => EdiabasNet.GetExceptionText(e);
}

/// <summary>Entry point the app finds by reflection, so the app itself does not reference EdiabasLib.</summary>
public static class EdiabasBackendFactory
{
    public static IDiagnosticBackend Create(string comPort, string ecuFolder) => new EdiabasBackend(comPort, ecuFolder);
}

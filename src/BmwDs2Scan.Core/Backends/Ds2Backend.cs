using System.Text;
using System.Text.RegularExpressions;
using BmwDs2Scan.Ds2;
using BmwDs2Scan.Modules;

namespace BmwDs2Scan.Backends;

/// <summary>
/// Speaks DS2 directly: works on Windows and Linux with any plain K-line adapter and needs no BMW files.
/// The commands used here are the ones DS2 modules share (identification 0x00, read fault memory 0x04, clear 0x05);
/// what the answer bytes mean differs from module to module, so fault memory is shown raw. For texts, use the
/// .prg backend.
/// </summary>
public sealed partial class Ds2Backend(Ds2Client client) : IDiagnosticBackend
{
    public const byte Identify = 0x00;
    public const byte ReadFaultMemory = 0x04;
    public const byte ClearFaultMemory = 0x05;

    public Ds2Client Client { get; } = client;
    public string Name => $"DS2 ({Client.Line.Name})";

    public Task<ScanResult> ProbeAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        try
        {
            var r = Client.Exchange(module.Address, Identify);
            return r.IsOk
                ? new ScanResult(module, ModuleState.Answered, Summary(r.Data))
                : new ScanResult(module, ModuleState.Error, $"answered {r.Status}");
        }
        catch (Ds2TimeoutException)
        {
            return new ScanResult(module, ModuleState.NoAnswer, "no answer");
        }
        catch (Ds2Exception e)
        {
            return new ScanResult(module, ModuleState.Error, e.Message);
        }
    }, ct);

    public Task<IdentResult> IdentAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        var r = Ensure(Client.Exchange(module.Address, Identify), module, "identification");
        var fields = new List<ResultField>();
        var part = PartNumber(r.Data);
        if (part is not null) fields.Add(new("Part number (guessed from the answer)", part));
        fields.Add(new("Answer as text", Printable(r.Data)));
        fields.Add(new("Answer length", $"{r.Data.Length} bytes"));
        return new IdentResult(module, fields, Ds2Frame.Hex(r.Data));
    }, ct);

    public Task<FaultReport> ReadFaultsAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        var r = Ensure(Client.Exchange(module.Address, ReadFaultMemory), module, "fault memory");
        var empty = r.Data.Length == 0 || r.Data.All(b => b == 0);
        var note = empty
            ? "The module returned no fault data."
            : "Raw fault memory. Its layout is different for each module; load the module's .prg file (EDIABAS backend) for codes and texts.";
        return new FaultReport(module, [], false, Ds2Frame.Hex(r.Data), note);
    }, ct);

    public Task ClearFaultsAsync(ModuleDefinition module, CancellationToken ct) => Task.Run(() =>
    {
        Ensure(Client.Exchange(module.Address, ClearFaultMemory), module, "clearing the fault memory");
    }, ct);

    public void Dispose() => Client.Line.Dispose();

    private static Ds2Response Ensure(Ds2Response r, ModuleDefinition m, string what) =>
        r.IsOk ? r : throw new Ds2Exception($"{m} refused {what}: {r.Status} (0x{(byte)r.Status:X2}).");

    /// <summary>BMW part numbers are 7 digits; many DS2 modules put them as ASCII at the start of the ident answer.</summary>
    internal static string? PartNumber(byte[] data)
    {
        var m = SevenDigits().Match(Encoding.ASCII.GetString(data.Select(b => b is >= 0x20 and < 0x7F ? b : (byte)' ').ToArray()));
        return m.Success ? m.Value : null;
    }

    internal static string Printable(byte[] data) =>
        new(data.Select(b => b is >= 0x20 and < 0x7F ? (char)b : '·').ToArray());

    private static string Summary(byte[] data) => PartNumber(data) is { } p ? $"part {p}" : $"{data.Length} bytes";

    [GeneratedRegex(@"\d{7}")]
    private static partial Regex SevenDigits();
}

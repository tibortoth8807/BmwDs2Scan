using System.Text;
using BmwDs2Scan.Ds2;

namespace BmwDs2Scan.Simulation;

/// <summary>A module inside the simulated car.</summary>
public sealed class SimulatedModule(byte address, byte[] ident, byte[] faultMemory)
{
    public byte Address { get; } = address;
    public byte[] Ident { get; } = ident;
    public byte[] FaultMemory { get; private set; } = faultMemory;
    public int ClearCount { get; private set; }

    internal byte[] Answer(byte command) => command switch
    {
        0x00 => [(byte)Ds2Status.Ok, .. Ident],
        0x04 => [(byte)Ds2Status.Ok, .. FaultMemory],
        0x05 => Clear(),
        _ => [(byte)Ds2Status.Rejected],
    };

    private byte[] Clear()
    {
        FaultMemory = new byte[FaultMemory.Length];
        ClearCount++;
        return [(byte)Ds2Status.Ok];
    }
}

/// <summary>
/// A K-line with simulated modules behind it, for tests and for the demo mode of the app: echoes every byte like a
/// real adapter, answers DS2 telegrams for known addresses and stays silent for others. Faults can be injected.
/// Reads never block: an empty line returns 0 at once, which the client treats as a timeout.
/// </summary>
public sealed class SimulatedKLine(IEnumerable<SimulatedModule> modules, bool echo = true) : IKLine
{
    private readonly Dictionary<byte, SimulatedModule> _modules = modules.ToDictionary(m => m.Address);
    private readonly Queue<byte> _rx = new();
    private readonly object _gate = new();

    public string Name => "simulated car";
    public IReadOnlyDictionary<byte, SimulatedModule> Modules => _modules;
    public List<byte[]> Requests { get; } = [];

    /// <summary>The next answer gets a wrong checksum.</summary>
    public int CorruptNext { get; set; }
    /// <summary>The next answers are "busy".</summary>
    public int BusyNext { get; set; }
    /// <summary>The next answer is cut after this many bytes (0 = off).</summary>
    public int TruncateNextTo { get; set; }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        Write(data.Span);
        return ValueTask.CompletedTask;
    }

    public ValueTask<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct) => new(Read(buffer.Span));

    private void Write(ReadOnlySpan<byte> data)
    {
        var bytes = data.ToArray();
        lock (_gate)
        {
            Requests.Add(bytes);
            if (echo) foreach (var b in bytes) _rx.Enqueue(b);
            if (!Ds2Frame.IsValid(bytes) || bytes.Length < 4 || !_modules.TryGetValue(bytes[0], out var module)) return;

            byte[] payload;
            if (BusyNext > 0) { BusyNext--; payload = [(byte)Ds2Status.Busy]; }
            else payload = module.Answer(bytes[2]);

            var answer = Ds2Frame.Build(module.Address, payload);
            if (CorruptNext > 0) { CorruptNext--; answer[^1] ^= 0xFF; }
            if (TruncateNextTo > 0) { answer = answer[..Math.Min(TruncateNextTo, answer.Length)]; TruncateNextTo = 0; }
            foreach (var b in answer) _rx.Enqueue(b);
        }
    }

    private int Read(Span<byte> buffer)
    {
        lock (_gate)
        {
            var n = 0;
            while (n < buffer.Length && _rx.Count > 0) buffer[n++] = _rx.Dequeue();
            return n;
        }
    }

    public void DiscardInput()
    {
        lock (_gate) _rx.Clear();
    }

    public void Dispose()
    {
    }

    /// <summary>A made-up E39 for the demo mode: numbers are fictional.</summary>
    public static SimulatedKLine DemoE39() => new(
    [
        new(0x12, Ascii("7500001", [0x02, 0x10, 0x31, 0x05, 0x12]), [0x02, 0x4A, 0x21, 0x03, 0x58, 0x00, 0x11, 0x01]),
        new(0x32, Ascii("7500002", [0x01, 0x04]), [0x00]),
        new(0x56, Ascii("7500003", [0x03, 0x02]), [0x01, 0x1C, 0x05, 0x01]),
        new(0xA4, Ascii("7500004", [0x0B, 0x01]), [0x01, 0x22, 0x40, 0x02]),
        new(0x44, Ascii("7500005", [0x03, 0x00]), [0x00]),
        new(0x80, Ascii("7500006", [0x2A, 0x11]), [0x00]),
        new(0x00, Ascii("7500007", [0x05, 0x01]), [0x00]),
        new(0x5B, Ascii("7500008", [0x02, 0x00]), [0x00]),
        new(0xD0, Ascii("7500009", [0x04, 0x02]), [0x01, 0x30, 0x02]),
    ]);

    private static byte[] Ascii(string partNumber, byte[] tail) => [.. Encoding.ASCII.GetBytes(partNumber), .. tail];
}

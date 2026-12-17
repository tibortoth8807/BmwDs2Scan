using BmwDs2Scan.Ds2;

namespace BmwDs2Scan.Hardware;

public enum AdapterKind
{
    /// <summary>Every byte came back: a plain K-line adapter, powered. The DS2 backend will work.</summary>
    PlainKLineWithEcho,
    /// <summary>Nothing came back: unpowered (ignition off, OBD pin 16), or an adapter that filters its echo or is not a K-line adapter.</summary>
    NoEcho,
    /// <summary>Something came back, but not what was sent: wrong baud rate/parity, a busy bus, or an adapter with its own firmware.</summary>
    UnexpectedEcho,
}

public sealed record ProbeResult(AdapterKind Kind, string Explanation, string Sent, string Received);

/// <summary>
/// Finds out whether a USB adapter is a plain K-line interface, without needing to know any module: a harmless DS2
/// telegram to an address no module uses is sent, and the adapter's echo is examined.
/// </summary>
public static class AdapterProbe
{
    /// <summary>Not used by any DS2 module in the module list.</summary>
    public const byte UnusedAddress = 0xEF;

    public static async Task<ProbeResult> RunAsync(IKLine line, CancellationToken ct = default)
    {
        var request = Ds2Frame.Build(UnusedAddress, [0x00]);
        line.DiscardInput();
        await line.WriteAsync(request, ct);
        var buffer = new byte[64];
        var n = 0;
        var timeout = TimeSpan.FromMilliseconds(500);
        while (n < buffer.Length)
        {
            var count = await line.ReadAsync(buffer.AsMemory(n), timeout, ct);
            if (count == 0) break;
            n += count;
            timeout = TimeSpan.FromMilliseconds(100);
        }
        var received = buffer.AsSpan(0, n).ToArray();
        var sent = Ds2Frame.Hex(request);
        var got = Ds2Frame.Hex(received);

        if (n == 0)
            return new(AdapterKind.NoEcho,
                "No echo. Check that the adapter has power: ignition on (it takes 12 V from OBD pin 16). If it has power, the adapter " +
                "either filters its own echo (try echo mode 'none') or is not a plain K-line adapter.", sent, got);
        if (received.AsSpan().StartsWith(request))
            return new(AdapterKind.PlainKLineWithEcho,
                "Plain K-line adapter: the telegram came back unchanged. The DS2 backend can use it.", sent, got);
        return new(AdapterKind.UnexpectedEcho,
            "Something came back, but not the telegram that was sent. Possible causes: another device talking on the bus, a cable " +
            "with its own firmware, or a different serial setting.", sent, got);
    }
}

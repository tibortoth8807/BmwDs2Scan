namespace BmwDs2Scan.Ds2;

/// <summary>
/// The physical line. A plain K-line adapter (FTDI USB-serial chip plus a K-line transceiver) puts every byte it
/// sends back on its receive side, because the K-line is a single wire: that echo has to be read and dropped.
/// Asynchronous, so the same code runs in a desktop app and in the browser (Web Serial), where nothing may block.
/// </summary>
public interface IKLine : IDisposable
{
    string Name { get; }
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);
    /// <summary>Reads up to <paramref name="buffer"/>.Length bytes; returns how many arrived before the timeout (0 = none).</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct);
    /// <summary>Drops anything waiting in the receive buffer.</summary>
    void DiscardInput();
}

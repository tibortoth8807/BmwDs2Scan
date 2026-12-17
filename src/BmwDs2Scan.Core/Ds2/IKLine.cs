namespace BmwDs2Scan.Ds2;

/// <summary>
/// The physical line. A plain K-line adapter (FTDI USB-serial chip plus a K-line transceiver) puts every byte it
/// sends back on its receive side, because the K-line is a single wire: that echo has to be read and dropped.
/// </summary>
public interface IKLine : IDisposable
{
    string Name { get; }
    void Write(ReadOnlySpan<byte> data);
    /// <summary>Reads up to <paramref name="buffer"/>.Length bytes; returns how many arrived before the timeout (0 = none).</summary>
    int Read(Span<byte> buffer, TimeSpan timeout);
    /// <summary>Drops anything waiting in the receive buffer.</summary>
    void DiscardInput();
}

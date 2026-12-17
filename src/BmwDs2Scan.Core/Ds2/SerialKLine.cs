using System.Diagnostics;
using System.IO.Ports;

namespace BmwDs2Scan.Ds2;

/// <summary>
/// K-line over a serial port: <c>COM3</c> on Windows, <c>/dev/ttyUSB0</c> on Linux (both through the FTDI chip of
/// the adapter). 9600 baud, 8 data bits, even parity, 1 stop bit.
/// </summary>
public sealed class SerialKLine : IKLine
{
    private readonly SerialPort _port;

    public SerialKLine(string portName, int baudRate = 9600)
    {
        _port = new SerialPort(portName, baudRate, Parity.Even, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            ReadTimeout = 50,
            WriteTimeout = 1000,
            // the adapter takes its power from the car (OBD pin 16); DTR/RTS are not used for K-line
            DtrEnable = false,
            RtsEnable = false,
        };
        _port.Open();
        _port.DiscardInBuffer();
    }

    public string Name => _port.PortName;

    public static string[] AvailablePorts() => SerialPort.GetPortNames().Order(StringComparer.Ordinal).ToArray();

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        _port.Write(data.ToArray(), 0, data.Length);
        return ValueTask.CompletedTask;
    }

    /// <summary>SerialPort's own async reads ignore timeouts on some platforms, so the blocking read runs on the thread pool.</summary>
    public ValueTask<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct) =>
        new(Task.Run(() => Read(buffer.Span, timeout), ct));

    private int Read(Span<byte> buffer, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        var total = 0;
        var chunk = new byte[buffer.Length];
        while (total < buffer.Length)
        {
            var left = timeout - watch.Elapsed;
            if (left <= TimeSpan.Zero) break;
            _port.ReadTimeout = Math.Max(1, (int)Math.Ceiling(left.TotalMilliseconds));
            try
            {
                var n = _port.Read(chunk, 0, buffer.Length - total);
                chunk.AsSpan(0, n).CopyTo(buffer[total..]);
                total += n;
            }
            catch (TimeoutException)
            {
                break;
            }
        }
        return total;
    }

    public void DiscardInput() => _port.DiscardInBuffer();

    public void Dispose()
    {
        if (_port.IsOpen) _port.Close();
        _port.Dispose();
    }
}

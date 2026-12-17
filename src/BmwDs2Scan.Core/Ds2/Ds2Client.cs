using System.Diagnostics;

namespace BmwDs2Scan.Ds2;

public enum EchoMode
{
    /// <summary>Plain K-line adapters: every sent byte comes back and is dropped.</summary>
    Expect,
    /// <summary>Adapters that filter their own echo.</summary>
    None,
}

public sealed record Ds2Options
{
    public EchoMode Echo { get; init; } = EchoMode.Expect;
    /// <summary>How long a module may take to start answering.</summary>
    public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromMilliseconds(400);
    /// <summary>Maximum gap inside one telegram.</summary>
    public TimeSpan ByteTimeout { get; init; } = TimeSpan.FromMilliseconds(100);
    /// <summary>Quiet time on the line between an answer and the next request.</summary>
    public TimeSpan Gap { get; init; } = TimeSpan.FromMilliseconds(25);
    /// <summary>Extra attempts when a module answers "busy" or the answer is corrupt.</summary>
    public int Retries { get; init; } = 2;
}

/// <summary>
/// Sends one request and reads one answer at a time. Single-threaded on purpose: the K-line is one shared wire.
/// Every byte on the line is reported to <see cref="Trace"/> so the log shows exactly what happened.
/// </summary>
public sealed class Ds2Client(IKLine line, Ds2Options? options = null)
{
    private readonly object _gate = new();
    private long _lastActivity;

    public Ds2Options Options { get; } = options ?? new Ds2Options();
    public IKLine Line { get; } = line;

    /// <summary>Line traffic: "→ 12 04 00 16", "← 12 0C A0 …", and problems.</summary>
    public event Action<string>? Trace;

    public Ds2Response Exchange(byte address, params byte[] payload)
    {
        lock (_gate)
        {
            Ds2Exception? last = null;
            for (var attempt = 0; attempt <= Options.Retries; attempt++)
            {
                try
                {
                    var response = ExchangeOnce(address, payload);
                    if (response.Status != Ds2Status.Busy) return response;
                    last = new Ds2Exception($"Module 0x{address:X2} stayed busy.");
                    Thread.Sleep(Options.AnswerTimeout);
                }
                catch (Ds2TimeoutException)
                {
                    throw; // an absent module does not appear by asking again
                }
                catch (Ds2Exception e)
                {
                    last = e;
                    Trace?.Invoke($"! {e.Message}{(attempt < Options.Retries ? ", retrying" : "")}");
                    Thread.Sleep(Options.AnswerTimeout);
                    Line.DiscardInput();
                }
            }
            throw last!;
        }
    }

    private Ds2Response ExchangeOnce(byte address, byte[] payload)
    {
        WaitForGap();
        var request = Ds2Frame.Build(address, payload);
        Line.DiscardInput();
        Trace?.Invoke("→ " + Ds2Frame.Hex(request));
        Line.Write(request);

        if (Options.Echo == EchoMode.Expect)
        {
            var echo = new byte[request.Length];
            var n = ReadExactly(echo, Options.AnswerTimeout);
            if (n < echo.Length)
                throw new Ds2Exception(n == 0
                    ? "No echo from the adapter: is it powered (ignition on, OBD pin 16) and is it a plain K-line adapter?"
                    : $"Incomplete echo ({n} of {echo.Length} bytes).");
            if (!echo.AsSpan().SequenceEqual(request))
                throw new Ds2Exception($"Echo differs from the request: {Ds2Frame.Hex(echo)} (bus collision or wrong baud rate).");
        }

        var header = new byte[2];
        var got = ReadExactly(header, Options.AnswerTimeout);
        if (got == 0) throw new Ds2TimeoutException($"No answer from module 0x{address:X2}.");
        if (got < 2) throw new Ds2Exception("Answer cut off after one byte.");
        if (header[0] != address) throw new Ds2Exception($"Answer from 0x{header[0]:X2}, expected 0x{address:X2}.");
        int length = header[1];
        if (length < Ds2Frame.Overhead + 1) throw new Ds2Exception($"Impossible answer length {length}.");

        var frame = new byte[length];
        header.CopyTo(frame, 0);
        var rest = ReadExactly(frame.AsSpan(2), Options.ByteTimeout);
        if (rest < length - 2) throw new Ds2Exception($"Answer cut off: {2 + rest} of {length} bytes: {Ds2Frame.Hex(frame.AsSpan(0, 2 + rest))}");
        Trace?.Invoke("← " + Ds2Frame.Hex(frame));
        _lastActivity = Stopwatch.GetTimestamp();
        if (!Ds2Frame.IsValid(frame)) throw new Ds2Exception($"Checksum error in {Ds2Frame.Hex(frame)}.");
        return Ds2Response.Parse(frame);
    }

    /// <summary>Reads until the buffer is full; <paramref name="firstByte"/> is the wait for the first byte, then <see cref="Ds2Options.ByteTimeout"/> between bytes.</summary>
    private int ReadExactly(Span<byte> buffer, TimeSpan firstByte)
    {
        var total = 0;
        var timeout = firstByte;
        while (total < buffer.Length)
        {
            var n = Line.Read(buffer[total..], timeout);
            if (n == 0) break;
            total += n;
            timeout = Options.ByteTimeout;
        }
        return total;
    }

    private void WaitForGap()
    {
        if (_lastActivity == 0) return;
        var since = Stopwatch.GetElapsedTime(_lastActivity);
        if (since < Options.Gap) Thread.Sleep(Options.Gap - since);
    }
}

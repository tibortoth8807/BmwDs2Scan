namespace BmwDs2Scan.Ds2;

/// <summary>
/// A DS2 telegram: <c>[address] [length] [data…] [checksum]</c>.
/// The length byte counts the whole telegram (address, length, data and checksum); the checksum is the XOR of
/// every byte before it. DS2 runs at 9600 baud, 8 data bits, even parity, on the single-wire K-line.
/// </summary>
public static class Ds2Frame
{
    public const int Overhead = 3; // address + length + checksum
    public const int MaxLength = 255;

    public static byte Checksum(ReadOnlySpan<byte> bytes)
    {
        byte x = 0;
        foreach (var b in bytes) x ^= b;
        return x;
    }

    /// <summary>Builds the telegram for <paramref name="address"/> with the given payload (command and arguments).</summary>
    public static byte[] Build(byte address, ReadOnlySpan<byte> payload)
    {
        var length = payload.Length + Overhead;
        if (length > MaxLength) throw new ArgumentException($"DS2 telegram too long ({length} bytes).", nameof(payload));
        var frame = new byte[length];
        frame[0] = address;
        frame[1] = (byte)length;
        payload.CopyTo(frame.AsSpan(2));
        frame[^1] = Checksum(frame.AsSpan(0, length - 1));
        return frame;
    }

    /// <summary>Checks the length byte and checksum of a complete telegram.</summary>
    public static bool IsValid(ReadOnlySpan<byte> frame) =>
        frame.Length >= Overhead && frame[1] == frame.Length && Checksum(frame[..^1]) == frame[^1];

    public static string Hex(ReadOnlySpan<byte> bytes)
    {
        var hex = Convert.ToHexString(bytes);
        var sb = new System.Text.StringBuilder(hex.Length * 3 / 2);
        for (var i = 0; i < hex.Length; i += 2)
        {
            if (i > 0) sb.Append(' ');
            sb.Append(hex, i, 2);
        }
        return sb.ToString();
    }
}

/// <summary>First data byte of an answer.</summary>
public enum Ds2Status : byte
{
    Ok = 0xA0,
    Busy = 0xA1,
    Rejected = 0xA2,
    ParameterError = 0xB0,
    FunctionError = 0xB1,
    NotAcknowledged = 0xFF,
}

/// <summary>A module's answer. <see cref="Data"/> is the payload after the status byte.</summary>
public sealed record Ds2Response(byte Address, Ds2Status Status, byte[] Data, byte[] Raw)
{
    public bool IsOk => Status == Ds2Status.Ok;

    public static Ds2Response Parse(byte[] frame)
    {
        if (!Ds2Frame.IsValid(frame)) throw new Ds2Exception($"Invalid DS2 telegram: {Ds2Frame.Hex(frame)}");
        if (frame.Length < Ds2Frame.Overhead + 1) throw new Ds2Exception($"DS2 answer without status byte: {Ds2Frame.Hex(frame)}");
        return new Ds2Response(frame[0], (Ds2Status)frame[2], frame[3..^1], frame);
    }
}

public class Ds2Exception(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>The module did not answer in time: usually not fitted, wrong address, or ignition off.</summary>
public sealed class Ds2TimeoutException(string message) : Ds2Exception(message);

using System.Diagnostics;
using BmwDs2Scan.Ds2;
using Microsoft.JSInterop;

namespace BmwDs2Scan.Web;

/// <summary>
/// The K-line through the browser's Web Serial API (Chrome and Edge on desktop). The browser asks the user which port
/// to open; the operating system's driver for the cable is still needed (Windows: COM port, Linux: ttyUSB).
/// Bytes are collected in JavaScript as they arrive and fetched from here; WebAssembly runs on one thread, so reads
/// wait with Task.Delay and never block.
/// </summary>
public sealed class WebSerialKLine : IKLine
{
    private readonly IJSInProcessObjectReference _js;

    private WebSerialKLine(IJSInProcessObjectReference js, string name)
    {
        _js = js;
        Name = name;
    }

    public string Name { get; }

    public static async Task<IJSInProcessObjectReference> ModuleAsync(IJSRuntime runtime) =>
        await runtime.InvokeAsync<IJSInProcessObjectReference>("import", "./js/webserial.js");

    /// <summary>Shows the browser's port picker and opens the chosen port; null when the user cancels.</summary>
    public static async Task<WebSerialKLine?> RequestAsync(IJSInProcessObjectReference module)
    {
        var name = await module.InvokeAsync<string?>("requestPort");
        return name is null ? null : new WebSerialKLine(module, name);
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var values = new int[data.Length];
        for (var i = 0; i < values.Length; i++) values[i] = data.Span[i];
        await _js.InvokeVoidAsync("write", ct, values);
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, TimeSpan timeout, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            var bytes = _js.Invoke<int[]>("take", buffer.Length);
            if (bytes.Length > 0)
            {
                for (var i = 0; i < bytes.Length; i++) buffer.Span[i] = (byte)bytes[i];
                return bytes.Length;
            }
            var error = _js.Invoke<string?>("error");
            if (error is not null) throw new IOException($"Serial port closed: {error}");
            if (watch.Elapsed >= timeout) return 0;
            await Task.Delay(3, ct);
        }
    }

    public void DiscardInput() => _js.InvokeVoid("discard");

    public void Dispose() => _ = _js.InvokeVoidAsync("close");
}

using System.Reflection;
using BmwDs2Scan.Ds2;
using BmwDs2Scan.Simulation;

namespace BmwDs2Scan.Backends;

public enum BackendKind { Ds2, Ediabas, Demo }

/// <summary>Creates a backend; shared by the desktop app and the command line.</summary>
public static class BackendFactory
{
    public const string EdiabasPlugin = "BmwDs2Scan.Ediabas.dll";

    public static IDiagnosticBackend Create(BackendKind kind, string? port, string? ecuFolder, Ds2Options? options, Action<string>? trace)
    {
        switch (kind)
        {
            case BackendKind.Demo:
            {
                var client = new Ds2Client(SimulatedKLine.DemoE39(), (options ?? new Ds2Options()) with { Gap = TimeSpan.FromMilliseconds(5) });
                if (trace is not null) client.Trace += trace;
                return new Ds2Backend(client);
            }
            case BackendKind.Ds2:
            {
                if (string.IsNullOrWhiteSpace(port)) throw new ArgumentException("Choose the adapter's serial port.");
                var client = new Ds2Client(new SerialKLine(port), options);
                if (trace is not null) client.Trace += trace;
                return new Ds2Backend(client);
            }
            case BackendKind.Ediabas:
                return CreateEdiabas(port, ecuFolder);
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    /// <summary>True when the Windows-only .prg plug-in sits next to the executable.</summary>
    public static bool EdiabasAvailable(out string reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "The .prg backend uses EdiabasLib, which runs on Windows only. On Linux the DS2 backend is available.";
            return false;
        }
        if (!File.Exists(Path.Combine(AppContext.BaseDirectory, EdiabasPlugin)))
        {
            reason = $"{EdiabasPlugin} is not installed next to the program (use the Windows release package).";
            return false;
        }
        reason = "";
        return true;
    }

    private static IDiagnosticBackend CreateEdiabas(string? port, string? ecuFolder)
    {
        if (!EdiabasAvailable(out var reason)) throw new PlatformNotSupportedException(reason);
        if (string.IsNullOrWhiteSpace(port)) throw new ArgumentException("Choose the adapter's COM port.");
        if (string.IsNullOrWhiteSpace(ecuFolder)) throw new ArgumentException("Choose the folder with the .prg files (for example C:\\EDIABAS\\Ecu).");
        var assembly = Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, EdiabasPlugin));
        var factory = assembly.GetType("BmwDs2Scan.Ediabas.EdiabasBackendFactory", throwOnError: true)!;
        var create = factory.GetMethod("Create", BindingFlags.Public | BindingFlags.Static)!;
        try
        {
            return (IDiagnosticBackend)create.Invoke(null, [port, ecuFolder])!;
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            throw e.InnerException;
        }
    }
}

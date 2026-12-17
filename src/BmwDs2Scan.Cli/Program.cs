using BmwDs2Scan.Backends;
using BmwDs2Scan.Ds2;
using BmwDs2Scan.Hardware;
using BmwDs2Scan.Modules;

// bmwds2scan — command line for the same functions as the desktop app; handy in the car and over SSH.
const string Usage = """
    usage: bmwds2scan-cli <command> [options]

    commands
      ports                      list serial ports
      probe                      check whether the adapter is a plain K-line adapter (needs --port)
      modules                    show the module list
      scan                       ask every listed module to identify itself
      ident  <module>            identification of one module (name like DME or SRS, or an address like 0x12)
      faults <module>            fault memory of one module
      clear  <module>            clear the fault memory of one module (asks for confirmation)

    options
      --port <name>              COM3 on Windows, /dev/ttyUSB0 on Linux
      --demo                     use the built-in simulated E39 instead of a car
      --backend ds2|ediabas      ds2 (default, raw bytes, Windows + Linux) or ediabas (decoded, Windows, needs --ecu)
      --ecu <folder>             folder with the BMW .prg/.grp files, e.g. C:\EDIABAS\Ecu
      --chassis <code>           only modules of this chassis, e.g. E39
      --modules <file>           use this module list instead of the built-in one
      --no-echo                  the adapter filters its own echo
      --trace                    print every byte on the line
      --yes                      do not ask before clearing (scripts)

    Unofficial software, not affiliated with BMW AG. Use at your own risk.
    """;

if (args.Length == 0 || args[0] is "-h" or "--help")
{
    Console.WriteLine(Usage);
    return 0;
}

var command = args[0];
string? Option(string name) => args.SkipWhile(a => a != name).Skip(1).FirstOrDefault();
bool Flag(string name) => args.Contains(name);
var target = args.Length > 1 && !args[1].StartsWith("--", StringComparison.Ordinal) ? args[1] : null;

try
{
    var catalog = ModuleCatalog.Load(Option("--modules"));
    switch (command)
    {
        case "ports":
            foreach (var p in SerialKLine.AvailablePorts()) Console.WriteLine(p);
            if (SerialKLine.AvailablePorts().Length == 0) Console.WriteLine("No serial ports. On Linux see scripts/linux-setup.sh.");
            return 0;

        case "modules":
            foreach (var m in catalog.ForChassis(Option("--chassis")))
                Console.WriteLine($"{m.AddressText}  {m.Name,-12} {m.Title,-45} {m.Sgbd,-10} {(m.Verified ? "" : "(unverified)")}");
            return 0;

        case "probe":
        {
            var port = Option("--port") ?? throw new ArgumentException("--port is required.");
            using var line = new SerialKLine(port);
            var r = await AdapterProbe.RunAsync(line);
            Console.WriteLine($"{r.Kind}\n{r.Explanation}\nsent:     {r.Sent}\nreceived: {r.Received}");
            return r.Kind == AdapterKind.PlainKLineWithEcho ? 0 : 1;
        }
    }

    var kind = Flag("--demo") ? BackendKind.Demo : Option("--backend") == "ediabas" ? BackendKind.Ediabas : BackendKind.Ds2;
    var options = new Ds2Options { Echo = Flag("--no-echo") ? EchoMode.None : EchoMode.Expect };
    Action<string>? trace = Flag("--trace") ? s => Console.Error.WriteLine("  " + s) : null;
    using var backend = BackendFactory.Create(kind, Option("--port"), Option("--ecu"), options, trace);
    Console.WriteLine($"Backend: {backend.Name}");
    var ct = CancellationToken.None;

    ModuleDefinition Module() =>
        (target is null ? null : catalog.Find(target)) ?? throw new ArgumentException($"Unknown module '{target}'. See 'bmwds2scan-cli modules'.");

    switch (command)
    {
        case "scan":
            Console.WriteLine("Asking every module to identify itself (ignition on)…");
            var results = await backend.ScanAsync(catalog.ForChassis(Option("--chassis")),
                new Progress<ScanResult>(_ => { }), ct);
            foreach (var r in results)
                Console.WriteLine($"{(r.State == ModuleState.Answered ? "✔" : r.State == ModuleState.NoAnswer ? "·" : "✖")} {r.Module.AddressText} {r.Module.Name,-12} {r.Message}");
            Console.WriteLine($"{results.Count(r => r.State == ModuleState.Answered)} of {results.Count} answered.");
            return 0;

        case "ident":
        {
            var r = await backend.IdentAsync(Module(), ct);
            foreach (var f in r.Fields) Console.WriteLine($"{f.Name}: {f.Value}");
            if (r.Raw is not null) Console.WriteLine($"Raw: {r.Raw}");
            return 0;
        }

        case "faults":
        {
            var r = await backend.ReadFaultsAsync(Module(), ct);
            foreach (var f in r.Faults)
            {
                Console.WriteLine($"{f.Code}  {f.Text}");
                foreach (var d in f.Details) Console.WriteLine($"      {d.Name}: {d.Value}");
            }
            if (r.Raw is not null) Console.WriteLine($"Raw: {r.Raw}");
            if (r.Note is not null) Console.WriteLine(r.Note);
            return 0;
        }

        case "clear":
        {
            var m = Module();
            if (!Flag("--yes"))
            {
                Console.Write($"Clear the fault memory of {m}? Note the faults first. Type YES to continue: ");
                if (Console.ReadLine()?.Trim() != "YES") { Console.WriteLine("Cancelled."); return 1; }
            }
            await backend.ClearFaultsAsync(m, ct);
            Console.WriteLine("Cleared. Read the fault memory again to see which faults come back.");
            return 0;
        }

        default:
            Console.Error.WriteLine($"Unknown command '{command}'.\n");
            Console.WriteLine(Usage);
            return 2;
    }
}
catch (Exception e) when (e is Ds2Exception or ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or InvalidOperationException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    if (e is UnauthorizedAccessException && OperatingSystem.IsLinux())
        Console.Error.WriteLine("On Linux your user needs to be in the 'dialout' group: see scripts/linux-setup.sh.");
    return 1;
}

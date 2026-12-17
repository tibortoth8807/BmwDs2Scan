using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BmwDs2Scan.Modules;

/// <summary>A control module: its DS2 address and, for the .prg backend, the EDIABAS file that describes it.</summary>
public sealed record ModuleDefinition(
    byte Address, string Name, string Title, string? Sgbd, IReadOnlyList<string> Chassis, bool Verified)
{
    public string AddressText => $"0x{Address:X2}";
    public override string ToString() => $"{Name} ({AddressText})";
}

/// <summary>
/// The list of modules to look for. A built-in list ships with the app; a <c>modules.json</c> next to the
/// executable (or given explicitly) replaces it, so addresses and file names can be corrected without a new build.
/// </summary>
public sealed class ModuleCatalog(IReadOnlyList<ModuleDefinition> modules)
{
    public IReadOnlyList<ModuleDefinition> Modules { get; } = modules;

    public IEnumerable<ModuleDefinition> ForChassis(string? chassis) =>
        string.IsNullOrWhiteSpace(chassis) ? Modules : Modules.Where(m => m.Chassis.Contains(chassis, StringComparer.OrdinalIgnoreCase));

    public ModuleDefinition? Find(string nameOrAddress) =>
        Modules.FirstOrDefault(m => string.Equals(m.Name, nameOrAddress, StringComparison.OrdinalIgnoreCase)
                                    || m.Name.Split('/').Contains(nameOrAddress, StringComparer.OrdinalIgnoreCase))
        ?? (TryParseAddress(nameOrAddress, out var a) ? Modules.FirstOrDefault(m => m.Address == a) ?? Custom(a) : null);

    /// <summary>A module that is not in the list, addressed directly.</summary>
    public static ModuleDefinition Custom(byte address) => new(address, $"0x{address:X2}", "Unlisted module", null, [], false);

    public static ModuleCatalog BuiltIn()
    {
        using var stream = typeof(ModuleCatalog).Assembly.GetManifestResourceStream("BmwDs2Scan.modules.json")
                           ?? throw new InvalidOperationException("Built-in module list missing.");
        return Parse(stream);
    }

    /// <summary><paramref name="path"/> if given, else modules.json next to the executable if present, else the built-in list.</summary>
    public static ModuleCatalog Load(string? path = null)
    {
        path ??= Path.Combine(AppContext.BaseDirectory, "modules.json");
        if (!File.Exists(path)) return BuiltIn();
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    public static ModuleCatalog Parse(Stream json)
    {
        var file = JsonSerializer.Deserialize<CatalogFile>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web) { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                   ?? throw new InvalidDataException("Empty module list.");
        var modules = file.Modules.Select(m =>
        {
            if (!TryParseAddress(m.Address, out var address)) throw new InvalidDataException($"Bad address '{m.Address}' for {m.Name}.");
            return new ModuleDefinition(address, m.Name, m.Title ?? m.Name, string.IsNullOrWhiteSpace(m.Sgbd) ? null : m.Sgbd, m.Chassis ?? [], m.Verified);
        }).ToList();
        return new ModuleCatalog(modules);
    }

    public static bool TryParseAddress(string? text, out byte address)
    {
        address = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? byte.TryParse(t[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address)
            : byte.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
    }

    private sealed record CatalogFile([property: JsonPropertyName("modules")] List<CatalogEntry> Modules);

    private sealed record CatalogEntry(string Address, string Name, string? Title, string? Sgbd, List<string>? Chassis, bool Verified);
}

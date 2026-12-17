using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BmwDs2Scan.Backends;
using BmwDs2Scan.Ds2;
using BmwDs2Scan.Hardware;
using BmwDs2Scan.Modules;

namespace BmwDs2Scan.App;

/// <summary>
/// One window: choose how to connect (top), find the modules (left), work with the selected module (right).
/// Every action runs off the UI thread; the K-line carries one conversation at a time, so actions are serialised.
/// </summary>
public sealed class MainWindow : Window
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, DejaVu Sans Mono, monospace");
    private static readonly string[] Chassis = ["All", "E36", "E38", "E39", "E46", "E52", "E53", "E83", "E85"];

    private readonly ModuleCatalog _catalog = ModuleCatalog.Load();
    private readonly SemaphoreSlim _busy = new(1, 1);
    private IDiagnosticBackend? _backend;

    private readonly ComboBox _backendKind = new() { Width = 220 };
    private readonly ComboBox _port = new() { Width = 160 };
    private readonly TextBox _ecuFolder = new() { Width = 260, Watermark = @"C:\EDIABAS\Ecu" };
    private readonly Button _browseEcu = new() { Content = "Browse…" };
    private readonly ComboBox _chassis = new() { Width = 90, ItemsSource = Chassis, SelectedIndex = 3 };
    private readonly ListBox _modules = new();
    private readonly TextBox _ident = ReadOnlyText();
    private readonly TextBox _faults = ReadOnlyText();
    private readonly TextBox _log = ReadOnlyText();
    private readonly TextBlock _status = new() { Margin = new Thickness(8, 4), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _selected = new() { FontSize = 18, FontWeight = FontWeight.SemiBold, Text = "No module selected" };
    private readonly StackPanel _ediabasRow = new() { Orientation = Orientation.Horizontal, Spacing = 6 };

    private sealed record BackendChoice(BackendKind Kind, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ModuleRow(ModuleDefinition Module, ScanResult? Scan)
    {
        public override string ToString()
        {
            var mark = Scan?.State switch { ModuleState.Answered => "●", ModuleState.NoAnswer => "○", ModuleState.Error => "✖", _ => " " };
            return $"{mark}  {Module.Name,-12} {Module.AddressText}   {Scan?.Message ?? Module.Title}";
        }
    }

    public MainWindow()
    {
        Title = "BmwDs2Scan – unofficial diagnostics for older BMWs";
        Width = 1100;
        Height = 720;
        MinWidth = 820;
        MinHeight = 520;

        var choices = new List<BackendChoice>
        {
            new(BackendKind.Ds2, "DS2 – K-line, raw (Windows + Linux)"),
            new(BackendKind.Ediabas, "EDIABAS .prg – decoded (Windows)"),
            new(BackendKind.Demo, "Demo car (no adapter)"),
        };
        _backendKind.ItemsSource = choices;
        _backendKind.SelectedIndex = 0;
        _backendKind.SelectionChanged += (_, _) => { Disconnect(); UpdateConnectionRow(); };
        _browseEcu.Click += async (_, _) => await BrowseEcuFolderAsync();
        _chassis.SelectionChanged += (_, _) => ShowModules(null);
        _modules.SelectionChanged += (_, _) => OnModuleSelected();

        var refresh = new Button { Content = "↻", Width = 36 };
        refresh.Click += (_, _) => RefreshPorts();
        var test = new Button { Content = "Test adapter" };
        test.Click += async (_, _) => await TestAdapterAsync();
        _ediabasRow.Children.Add(Label(".prg folder"));
        _ediabasRow.Children.Add(_ecuFolder);
        _ediabasRow.Children.Add(_browseEcu);

        var top = new WrapPanel { Margin = new Thickness(8), Orientation = Orientation.Horizontal };
        foreach (var c in new Control[] { Label("Connection"), _backendKind, Label("Port"), _port, refresh, test, _ediabasRow, Label("Chassis"), _chassis })
        {
            c.Margin = new Thickness(0, 0, 8, 6);
            c.VerticalAlignment = VerticalAlignment.Center;
            top.Children.Add(c);
        }

        var scan = new Button { Content = "Scan modules", HorizontalAlignment = HorizontalAlignment.Stretch };
        scan.Click += async (_, _) => await ScanAsync();
        _modules.FontFamily = Mono;
        var left = new DockPanel { Margin = new Thickness(8, 0, 4, 8) };
        DockPanel.SetDock(scan, Dock.Top);
        left.Children.Add(scan);
        left.Children.Add(new Border { Margin = new Thickness(0, 6, 0, 0), BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Child = _modules });

        var identButton = new Button { Content = "Read identification" };
        identButton.Click += async (_, _) => await RunOnSelectedAsync(IdentAsync);
        var faultsButton = new Button { Content = "Read fault memory" };
        faultsButton.Click += async (_, _) => await RunOnSelectedAsync(ReadFaultsAsync);
        var clearButton = new Button { Content = "Clear fault memory…", Foreground = Brushes.DarkRed };
        clearButton.Click += async (_, _) => await RunOnSelectedAsync(ClearFaultsAsync);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8) };
        actions.Children.Add(identButton);
        actions.Children.Add(faultsButton);
        actions.Children.Add(clearButton);

        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Identification", Content = _ident });
        tabs.Items.Add(new TabItem { Header = "Fault memory", Content = _faults });
        tabs.Items.Add(new TabItem { Header = "Line log", Content = _log });

        var right = new DockPanel { Margin = new Thickness(4, 0, 8, 8) };
        DockPanel.SetDock(_selected, Dock.Top);
        DockPanel.SetDock(actions, Dock.Top);
        right.Children.Add(_selected);
        right.Children.Add(actions);
        right.Children.Add(tabs);

        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("380,*") };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        body.Children.Add(left);
        body.Children.Add(right);

        var footer = new TextBlock
        {
            Margin = new Thickness(8, 0, 8, 6),
            FontSize = 11,
            Foreground = Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Text = "Unofficial open-source software, not affiliated with BMW AG. Reading is safe; clearing faults changes the module. " +
                   "Use at your own risk, with the engine off and a healthy battery.",
        };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(_status, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(footer);
        root.Children.Add(_status);
        root.Children.Add(body);
        Content = root;

        RefreshPorts();
        UpdateConnectionRow();
        ShowModules(null);
        Status("Ignition on, adapter plugged in. Choose the port, then Test adapter or Scan modules. No car? Choose Demo car.");
        Closed += (_, _) => Disconnect();
    }

    // ---- connection ----

    private BackendKind Kind => (_backendKind.SelectedItem as BackendChoice)?.Kind ?? BackendKind.Ds2;

    private void UpdateConnectionRow()
    {
        _ediabasRow.IsVisible = Kind == BackendKind.Ediabas;
        _port.IsEnabled = Kind != BackendKind.Demo;
        if (Kind == BackendKind.Ediabas && !BackendFactory.EdiabasAvailable(out var reason)) Status(reason);
    }

    private void RefreshPorts()
    {
        var ports = SerialKLine.AvailablePorts();
        _port.ItemsSource = ports;
        _port.SelectedIndex = ports.Length > 0 ? ports.Length - 1 : -1;
        if (ports.Length == 0 && Kind != BackendKind.Demo)
            Status(OperatingSystem.IsLinux()
                ? "No serial port found. Plug in the adapter; for the BMW Scanner 1.4 box run scripts/linux-setup.sh once."
                : "No COM port found. Plug in the adapter; for the BMW Scanner 1.4 box enable 'Load VCP' in its driver settings (see README).");
    }

    private async Task BrowseEcuFolderAsync()
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Folder with the .prg files", AllowMultiple = false });
        if (folders.Count > 0) _ecuFolder.Text = folders[0].Path.LocalPath;
    }

    private IDiagnosticBackend Backend()
    {
        if (_backend is not null) return _backend;
        _backend = BackendFactory.Create(Kind, _port.SelectedItem as string, _ecuFolder.Text, new Ds2Options(), line => Dispatcher.UIThread.Post(() => AppendLog(line)));
        AppendLog($"— connected: {_backend.Name}");
        return _backend;
    }

    private void Disconnect()
    {
        _backend?.Dispose();
        _backend = null;
    }

    // ---- actions ----

    private async Task TestAdapterAsync()
    {
        if (Kind == BackendKind.Demo) { Status("The demo car needs no adapter."); return; }
        if (_port.SelectedItem is not string port) { Status("Choose a port first."); return; }
        await Exclusive(async () =>
        {
            Disconnect();
            var result = await Task.Run(() =>
            {
                using var line = new SerialKLine(port);
                return AdapterProbe.Run(line);
            });
            AppendLog($"adapter test: sent {result.Sent} / received {result.Received}");
            Status($"{result.Kind}: {result.Explanation}");
        });
    }

    private async Task ScanAsync()
    {
        await Exclusive(async () =>
        {
            var backend = Backend();
            ShowModules(null);
            var results = new Dictionary<byte, ScanResult>();
            var modules = Modules().ToList();
            Status($"Scanning {modules.Count} modules…");
            await backend.ScanAsync(modules, new Progress<ScanResult>(r =>
            {
                results[r.Module.Address] = r;
                ShowModules(results);
            }), CancellationToken.None);
            Status($"{results.Values.Count(r => r.State == ModuleState.Answered)} of {modules.Count} modules answered. Select one on the left.");
        });
    }

    private async Task IdentAsync(ModuleDefinition m)
    {
        var r = await Backend().IdentAsync(m, CancellationToken.None);
        var sb = new StringBuilder();
        foreach (var f in r.Fields) sb.AppendLine($"{f.Name}: {f.Value}");
        if (r.Raw is not null) sb.AppendLine().AppendLine($"Raw answer: {r.Raw}");
        _ident.Text = sb.ToString();
        Status($"{m.Name}: identification read.");
    }

    private async Task ReadFaultsAsync(ModuleDefinition m)
    {
        var r = await Backend().ReadFaultsAsync(m, CancellationToken.None);
        _faults.Text = FormatFaults(r);
        Status(r.Decoded ? $"{m.Name}: {r.Faults.Count} fault(s)." : $"{m.Name}: fault memory read (raw).");
    }

    private async Task ClearFaultsAsync(ModuleDefinition m)
    {
        var ok = await ConfirmDialog.AskAsync(this, $"Clear the fault memory of {m.Name}?",
            "The stored faults are deleted from the module. Read and note them first: a fault that comes back right away " +
            "is still present. Clearing does not repair anything.\n\nAn airbag (SRS) fault light that stays on after clearing " +
            "means the system is not working: have it checked.", "Clear fault memory");
        if (!ok) return;
        await Backend().ClearFaultsAsync(m, CancellationToken.None);
        Status($"{m.Name}: fault memory cleared. Reading it again…");
        await ReadFaultsAsync(m);
    }

    internal static string FormatFaults(FaultReport r)
    {
        var sb = new StringBuilder();
        if (r.Faults.Count > 0)
        {
            foreach (var f in r.Faults)
            {
                sb.AppendLine($"{f.Code}  {f.Text}");
                foreach (var d in f.Details) sb.AppendLine($"        {d.Name}: {d.Value}");
                sb.AppendLine();
            }
        }
        if (r.Raw is not null) sb.AppendLine($"Raw fault memory: {r.Raw}");
        if (r.Note is not null) sb.AppendLine().AppendLine(r.Note);
        return sb.ToString();
    }

    private async Task RunOnSelectedAsync(Func<ModuleDefinition, Task> action)
    {
        if (_modules.SelectedItem is not ModuleRow row) { Status("Select a module on the left first."); return; }
        await Exclusive(() => action(row.Module));
    }

    /// <summary>One action at a time; errors go to the status line instead of crashing the window.</summary>
    private async Task Exclusive(Func<Task> action)
    {
        if (!await _busy.WaitAsync(0)) { Status("Busy, please wait…"); return; }
        try
        {
            await action();
        }
        catch (Exception e) when (e is Ds2Exception or IOException or UnauthorizedAccessException or ArgumentException
                                      or InvalidOperationException or PlatformNotSupportedException)
        {
            Status("Error: " + e.Message + (e is UnauthorizedAccessException && OperatingSystem.IsLinux() ? " (add your user to the 'dialout' group)" : ""));
            AppendLog("! " + e.Message);
            if (e is IOException or UnauthorizedAccessException) Disconnect();
        }
        finally
        {
            _busy.Release();
        }
    }

    // ---- view helpers ----

    private IEnumerable<ModuleDefinition> Modules() =>
        _catalog.ForChassis(_chassis.SelectedItem is string c && c != "All" ? c : null);

    private void ShowModules(IReadOnlyDictionary<byte, ScanResult>? scan)
    {
        var selected = (_modules.SelectedItem as ModuleRow)?.Module.Address;
        var rows = Modules().Select(m => new ModuleRow(m, scan is not null && scan.TryGetValue(m.Address, out var r) ? r : null)).ToList();
        _modules.ItemsSource = rows;
        if (selected is not null) _modules.SelectedItem = rows.FirstOrDefault(r => r.Module.Address == selected);
    }

    private void OnModuleSelected()
    {
        if (_modules.SelectedItem is not ModuleRow row) return;
        var m = row.Module;
        _selected.Text = $"{m.Name}  ·  {m.Title}  ·  {m.AddressText}{(m.Verified ? "" : "  (address not verified)")}";
    }

    private void AppendLog(string line)
    {
        _log.Text = (_log.Text?.Length > 200_000 ? _log.Text[^100_000..] : _log.Text) + DateTime.Now.ToString("HH:mm:ss.fff") + "  " + line + Environment.NewLine;
        _log.CaretIndex = _log.Text.Length;
    }

    private void Status(string text) => _status.Text = text;

    private static TextBlock Label(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };

    private static TextBox ReadOnlyText() => new()
    {
        IsReadOnly = true,
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        FontFamily = Mono,
        Margin = new Thickness(0, 6, 0, 0),
    };
}

/// <summary>Yes/no question; Avalonia has no built-in message box.</summary>
internal sealed class ConfirmDialog : Window
{
    private ConfirmDialog(string title, string text, string confirm)
    {
        Title = title;
        Width = 480;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var yes = new Button { Content = confirm, Foreground = Brushes.DarkRed };
        var no = new Button { Content = "Cancel", IsDefault = true };
        yes.Click += (_, _) => Close(true);
        no.Click += (_, _) => Close(false);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(no);
        buttons.Children.Add(yes);

        var panel = new StackPanel { Margin = new Thickness(16), Spacing = 12 };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 16, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(buttons);
        Content = panel;
    }

    public static async Task<bool> AskAsync(Window owner, string title, string text, string confirm) =>
        await new ConfirmDialog(title, text, confirm).ShowDialog<bool?>(owner) == true;
}

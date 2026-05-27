using System.Diagnostics;
using HornrespBridge.Core;
using HornrespBridge.Core.Automation;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;

// Standalone Win32 harness for M1a/M1b — drives and probes Hornresp WITHOUT Rhino:
//   run          → write record, import, calculate, export, parse (the real bridge)
//   windows      → list the process's top-level windows (find the form that owns the menu)
//   menu         → dump the form's Win32 menu tree with command ids
//   children     → list the form's child controls (buttons, text boxes)
//   form <title> → list a child form's controls (e.g. "Export")
//   exportrecord → drive File>Export>Hornresp Record and print the captured record
//   capturefmt   → drive the Export form directly and print the produced file
//   probe <id>   → post a WM_COMMAND menu id and show which window appeared

string mode = args.Length > 0 ? args[0].Trim().ToLowerInvariant() : "run";

var cfg = HornrespConfig.Detect();
Console.WriteLine($"Hornresp exe : {cfg.ExePath}  (exists={cfg.IsValid})");
Console.WriteLine($"Import dir   : {cfg.ImportDir}");
Console.WriteLine($"Export dir   : {cfg.ExportDir}");
Console.WriteLine();

switch (mode)
{
    case "menu":
        DumpMenu(cfg);
        break;
    case "children":
        DumpChildren(cfg);
        break;
    case "windows":
        DumpWindows(cfg);
        break;
    case "exportrecord":
        ExportRecord(cfg);
        break;
    case "probe":
        Probe(cfg, args);
        break;
    case "import":
        ImportTest(cfg, args);
        break;
    case "calc":
        CalcTest(cfg, args);
        break;
    case "genfile":
        Console.WriteLine(new HornrespImportSerializer().ToImportText(HornrespRecord.Default()));
        break;
    case "form":
        InspectForm(cfg, args);
        break;
    case "capturefmt":
        CaptureFormat(cfg);
        break;
    case "run":
        RunEndToEnd(cfg);
        break;
    default:
        Console.WriteLine("Usage: AutomationSpike [run|windows|menu|children|form|exportrecord|capturefmt|probe]");
        break;
}

void RunEndToEnd(HornrespConfig cfg)
{
    if (!cfg.IsValid)
    {
        Console.WriteLine("Hornresp not found — set the path and retry.");
        return;
    }

    var record = HornrespRecord.Default();
    var exports = new[] { ExportType.Spl, ExportType.Impedance, ExportType.Phase, ExportType.Displacement };
    var session = new HornrespSession(cfg);

    try
    {
        var result = session.Run(record, exports,
            progress: (msg, frac) => Console.WriteLine($"[{frac,4:P0}] {msg}"));

        Console.WriteLine();
        Console.WriteLine("=== Results ===");
        foreach (var (type, curve) in result.Curves)
            Console.WriteLine($"  {type,-12} {curve.Points.Count,4} points  hasPhase={curve.HasPhase}");
    }
    catch (Exception ex)
    {
        Console.WriteLine();
        Console.WriteLine($"FAILED: {ex.GetType().Name}: {ex.Message}");
        Console.WriteLine("Expected until the M1a window map (HornrespWindowMap) is verified. " +
                          "Run `AutomationSpike inspect` to gather the real menu/dialog identifiers.");
    }
}

// Drive the custom "Export Hornresp Record" VB6 form (type a name, click Save) and read the
// resulting file from the Export folder — this captures the exact import/export record format.
void CaptureFormat(HornrespConfig cfg)
{
    if (!cfg.IsValid) { Console.WriteLine("Hornresp not found."); return; }
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Launch Hornresp first (run `inspect`)."); return; }

    string name = "ghbridge_capture";
    foreach (var f in Directory.GetFiles(cfg.ExportDir, name + ".*")) File.Delete(f);

    // Open the export form if not already open.
    IntPtr form = FindWindowByTitle(proc, "Export Hornresp Record");
    if (form == IntPtr.Zero)
    {
        IntPtr main = ResolveForm(proc);
        Win32Menu.PostCommand(main, Win32Menu.FindCommandId(main, HornrespWindowMap.ExportRecordMenuPath));
        for (int i = 0; i < 30 && form == IntPtr.Zero; i++) { Thread.Sleep(100); form = FindWindowByTitle(proc, "Export Hornresp Record"); }
    }
    if (form == IntPtr.Zero) { Console.WriteLine("Export form did not open."); return; }

    var textBox = Win32Controls.FirstVisibleOfClass(form, "ThunderRT6TextBox");
    var save = Win32Controls.FindByText(form, "Save");
    if (textBox == null || save == null) { Console.WriteLine("Could not find textbox/Save on export form."); return; }

    Win32Controls.SetText(textBox.Value.Handle, name);
    Thread.Sleep(200);
    Win32Controls.Click(save.Value.Handle);
    Thread.Sleep(1200);

    var produced = Directory.GetFiles(cfg.ExportDir, name + ".*");
    if (produced.Length == 0) { Console.WriteLine($"No file produced in {cfg.ExportDir}."); return; }

    foreach (var file in produced)
    {
        Console.WriteLine($"=== {file} ===");
        Console.WriteLine(File.ReadAllText(file));
    }
}

IntPtr FindWindowByTitle(Process proc, string titleContains) =>
    Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id)
        .FirstOrDefault(w => w.Text.Contains(titleContains, StringComparison.OrdinalIgnoreCase)).Handle;

void InspectForm(HornrespConfig cfg, string[] cmdArgs)
{
    string needle = cmdArgs.Length > 1 ? cmdArgs[1] : "Export";
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Hornresp not running."); return; }

    var win = Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id)
        .FirstOrDefault(w => w.Text.Contains(needle, StringComparison.OrdinalIgnoreCase));
    if (win.Handle == IntPtr.Zero) { Console.WriteLine($"No window matching '{needle}'."); return; }

    Console.WriteLine($"Window '{win.Text}' hwnd={win.Handle} class={win.ClassName} menu={Win32Menu.HasMenu(win.Handle)}");
    Console.WriteLine();
    foreach (var c in Win32Controls.Enumerate(win.Handle))
        Console.WriteLine($"  [{c.ClassName,-26}] vis={(c.Visible ? "Y" : "n")} " +
                          $"({c.X},{c.Y} {c.Width}x{c.Height}) text='{c.Text}'");
}

// Import + calculate, then dump windows (with All-Chart-Data-menu flag) and the input form's
// menu — to see whether/where a result chart window appears after Calculate.
void CalcTest(HornrespConfig cfg, string[] cmdArgs)
{
    string name = cmdArgs.Length > 1 ? cmdArgs[1] : "default_record";
    string path = Path.Combine(cfg.ImportDir, name + ".txt");

    using var driver = new HornrespAutomationDriver(cfg);
    driver.LaunchOrAttach();
    if (File.Exists(path))
        try { driver.ImportRecord(path); Console.WriteLine("imported"); }
        catch (Exception ex) { Console.WriteLine("import: " + ex.Message); }
    try { driver.Calculate(); Console.WriteLine("calculated"); }
    catch (Exception ex) { Console.WriteLine("calc: " + ex.Message); }

    Thread.Sleep(1200);
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Hornresp exited."); return; }

    Console.WriteLine();
    Console.WriteLine("Visible windows:");
    IntPtr input = IntPtr.Zero;
    foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id))
    {
        if (!w.Visible) continue;
        bool menu = Win32Menu.HasMenu(w.Handle);
        bool allChart = menu && Win32Menu.FindCommandId(w.Handle, HornrespWindowMap.AllChartDataMenuPath) >= 0;
        Console.WriteLine($"  [{w.ClassName,-22}] menu={menu} allChartData={allChart} '{w.Text}'");
        if (w.Text.Contains("Input Parameters")) input = w.Handle;
    }

    if (input != IntPtr.Zero)
    {
        Console.WriteLine();
        Console.WriteLine("Input form menu:");
        Console.WriteLine(Win32Menu.Dump(input));
    }
}

// Import an existing file from Hornresp's Import folder via the driver, then report whether an
// error dialog appeared — isolates import automation from generated-file content.
void ImportTest(HornrespConfig cfg, string[] cmdArgs)
{
    string name = cmdArgs.Length > 1 ? cmdArgs[1] : "default_record";
    string path = Path.Combine(cfg.ImportDir, name + ".txt");
    if (!File.Exists(path)) { Console.WriteLine($"Not found: {path}"); return; }

    using var driver = new HornrespAutomationDriver(cfg);
    driver.LaunchOrAttach();
    try
    {
        driver.ImportRecord(path);
        Console.WriteLine($"ImportRecord('{name}') returned without throwing.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"ImportRecord threw: {ex.Message}");
    }

    Thread.Sleep(1000);
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc != null)
    {
        Console.WriteLine("Visible windows after import:");
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id))
            if (w.Visible)
                Console.WriteLine($"  [{w.ClassName,-22}] '{w.Text}'");
    }
}

void Probe(HornrespConfig cfg, string[] cmdArgs)
{
    int id = cmdArgs.Length > 1 && int.TryParse(cmdArgs[1], out var v) ? v : 126; // default: About
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Hornresp not running."); return; }

    IntPtr form = ResolveForm(proc);
    Console.WriteLine($"Before: {Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id).Count(w => w.Visible)} visible windows");
    Console.WriteLine($"Posting WM_COMMAND id={id} to form hwnd={form} ...");
    Win32Menu.PostCommand(form, id);
    Thread.Sleep(1800);

    Console.WriteLine();
    Console.WriteLine("After — top-level windows of the process:");
    foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id))
        Console.WriteLine($"  hwnd={w.Handle} [{w.ClassName,-22}] vis={(w.Visible ? "Y" : "n")} text='{w.Text}'");
}

void ExportRecord(HornrespConfig cfg)
{
    if (!cfg.IsValid) { Console.WriteLine("Hornresp not found."); return; }

    string outPath = Path.Combine(Directory.GetCurrentDirectory(), "samples", "import", "captured_record.txt");
    using var driver = new HornrespAutomationDriver(cfg);
    driver.LaunchOrAttach();
    Console.WriteLine($"Exporting current record to: {outPath}");
    driver.ExportRecord(outPath);

    for (int i = 0; i < 40 && !File.Exists(outPath); i++) Thread.Sleep(100);
    if (!File.Exists(outPath)) { Console.WriteLine("Export file did not appear."); return; }

    Console.WriteLine();
    Console.WriteLine("=== Captured Hornresp record (import/export format) ===");
    Console.WriteLine(File.ReadAllText(outPath));
}

void DumpWindows(HornrespConfig cfg)
{
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Hornresp not running."); return; }

    var windows = Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id);
    Console.WriteLine($"Hornresp PID={proc.Id} — {windows.Count} top-level window(s)");
    Console.WriteLine();
    foreach (var w in windows)
    {
        int childCount = Win32Controls.Enumerate(w.Handle).Count;
        bool hasMenu = Win32Menu.HasMenu(w.Handle);
        Console.WriteLine($"  hwnd={w.Handle} [{w.ClassName,-26}] vis={(w.Visible ? "Y" : "n")} " +
                          $"menu={(hasMenu ? "Y" : "n")} children={childCount,-4} " +
                          $"({w.X},{w.Y} {w.Width}x{w.Height}) text='{w.Text}'");
    }
}

// The real Hornresp UI lives on a ThunderRT6FormDC form (visible + has a menu), NOT the
// ThunderRT6Main shell that MainWindowHandle/UIA return.
IntPtr ResolveForm(Process proc)
{
    var windows = Win32Controls.TopLevelWindowsOfProcess((uint)proc.Id);
    var form = windows.FirstOrDefault(w => w.Visible && Win32Menu.HasMenu(w.Handle));
    if (form.Handle != IntPtr.Zero) return form.Handle;
    form = windows.FirstOrDefault(w => w.Visible && w.ClassName == "ThunderRT6FormDC");
    return form.Handle != IntPtr.Zero ? form.Handle : proc.MainWindowHandle;
}

void DumpChildren(HornrespConfig cfg)
{
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null) { Console.WriteLine("Hornresp not running."); return; }

    IntPtr hwnd = ResolveForm(proc);
    var controls = Win32Controls.Enumerate(hwnd);
    Console.WriteLine($"Hornresp PID={proc.Id} form hwnd={hwnd} — {controls.Count} child controls");
    Console.WriteLine();

    // Group by class so the structure is obvious; show captioned controls (buttons/menus) first.
    foreach (var c in controls.OrderByDescending(c => c.Text.Length).ThenBy(c => c.ClassName))
    {
        if (string.IsNullOrWhiteSpace(c.Text) && !c.Visible) continue;
        Console.WriteLine($"  [{c.ClassName,-26}] vis={(c.Visible ? "Y" : "n")} " +
                          $"({c.X},{c.Y} {c.Width}x{c.Height}) text='{c.Text}'");
    }
}

void DumpMenu(HornrespConfig cfg)
{
    var proc = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
    if (proc == null)
    {
        if (!cfg.IsValid) { Console.WriteLine("Hornresp not running and not found — cannot dump menu."); return; }
        proc = Process.Start(new ProcessStartInfo(cfg.ExePath) { UseShellExecute = true });
        proc!.WaitForInputIdle(10000);
        Thread.Sleep(1500);
    }

    IntPtr hwnd = ResolveForm(proc);
    Console.WriteLine($"Hornresp PID={proc.Id}  form hwnd={hwnd}");
    Console.WriteLine();
    Console.WriteLine("=== Win32 menu tree (copy command ids into HornrespWindowMap) ===");
    Console.WriteLine(Win32Menu.Dump(hwnd));
}


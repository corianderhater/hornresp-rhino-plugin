using System.Diagnostics;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Automation;

/// <summary>
/// Drives Hornresp (a VB6 app) entirely through the Win32 API. UI Automation is useless here — the
/// app exposes nothing through UIA — but its windows, menus and controls are all real Win32 objects:
/// <list type="bullet">
/// <item>Menus are invoked by posting <c>WM_COMMAND</c> with the item's command id (<see cref="Win32Menu"/>).</item>
/// <item>Buttons / text boxes are child HWNDs driven with <c>BM_CLICK</c> / <c>WM_SETTEXT</c> (<see cref="Win32Controls"/>).</item>
/// <item>Import/Export use Hornresp's own VB6 forms (NOT common dialogs): pick a record by name + click a button.</item>
/// </list>
/// Parameters are set by importing a generated record file, not by typing into the form's
/// (caption-less) parameter boxes.
/// </summary>
public sealed class HornrespAutomationDriver : IHornrespDriver
{
    private readonly HornrespConfig _config;
    private Process? _process;
    private IntPtr _formHandle;
    private bool _weLaunched;

    public HornrespAutomationDriver(HornrespConfig config) => _config = config;

    public void LaunchOrAttach()
    {
        _process = Process.GetProcessesByName(HornrespWindowMap.ProcessName).FirstOrDefault(p => !p.HasExited);
        if (_process != null)
        {
            _weLaunched = false;
        }
        else
        {
            if (!File.Exists(_config.ExePath))
                throw new HornrespAutomationException($"Hornresp executable not found at '{_config.ExePath}'.");
            _process = Process.Start(new ProcessStartInfo(_config.ExePath)
            {
                WorkingDirectory = string.IsNullOrEmpty(_config.WorkingDir)
                    ? Path.GetDirectoryName(_config.ExePath)
                    : _config.WorkingDir,
                UseShellExecute = true,
            }) ?? throw new HornrespAutomationException("Failed to start Hornresp.");
            _weLaunched = true;
        }

        // The real UI is a visible top-level form that owns a Win32 menu (ThunderRT6FormDC,
        // "Hornresp - Input Parameters") — NOT the ThunderRT6Main shell.
        _formHandle = WaitForWindow(
            () => Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id)
                .FirstOrDefault(w => w.Visible && Win32Menu.HasMenu(w.Handle)).Handle,
            _config.TimeoutMs);

        if (_formHandle == IntPtr.Zero)
            throw new HornrespAutomationException(
                "Could not find the Hornresp input-parameters form (a visible window owning a menu).");

        NativeMethods.BringToFront(_formHandle);
    }

    public void ImportRecord(string recordFilePath)
    {
        EnsureReady();
        if (!File.Exists(recordFilePath))
            throw new HornrespAutomationException($"Record file to import does not exist: '{recordFilePath}'.");

        InvokeMenu(HornrespWindowMap.ImportRecordMenuPath);

        var form = WaitForWindow(() => FindChildFormByTitle("Import Hornresp Record"), _config.TimeoutMs);
        if (form == IntPtr.Zero)
            throw new HornrespAutomationException("The 'Import Hornresp Record' form did not appear.");

        // The file is already in Hornresp's Import folder; select it by name then accept.
        // TODO M1a: the Import form's exact controls are not yet inspected (the Export form is — they
        // are assumed analogous: a name text box + an accept button). Verify the button caption.
        DriveRecordForm(form, Path.GetFileNameWithoutExtension(recordFilePath),
            HornrespWindowMap.OpenButtonNames);
    }

    public void Calculate()
    {
        EnsureReady();
        NativeMethods.BringToFront(_formHandle);

        var button = Win32Controls.FindByText(_formHandle, HornrespWindowMap.CalculateButtonText)
                     ?? throw new HornrespAutomationException(
                         $"Could not find the '{HornrespWindowMap.CalculateButtonText}' button on the Hornresp form.");
        Win32Controls.Click(button.Handle);

        // TODO M1a: replace the settle delay with explicit completion detection once post-Calculate
        // window behaviour is characterised.
        Thread.Sleep(700);
    }

    public void ExportAllChartData(string targetPath)
    {
        EnsureReady();

        // After Calculate, result curves live on chart windows (e.g. "Hornresp - Acoustical Power"),
        // each with its own menu where File > Export > All Chart Data writes every curve to one file.
        IntPtr chart = WaitForWindow(FindChartWindow, _config.TimeoutMs);
        if (chart == IntPtr.Zero)
        {
            TryOpenChartViaWindowMenu();           // fallback: ask the input form to open a chart
            chart = WaitForWindow(FindChartWindow, _config.TimeoutMs);
        }
        if (chart == IntPtr.Zero)
            throw new HornrespAutomationException(
                "No Hornresp chart window offering 'File > Export > All Chart Data' was found. Did Calculate run?");

        NativeMethods.BringToFront(chart);
        int id = Win32Menu.FindCommandId(chart, HornrespWindowMap.AllChartDataMenuPath);
        if (id < 0)
            throw new HornrespAutomationException("'File > Export > All Chart Data' not found on the chart window.");
        if (!Win32Menu.PostCommand(chart, id))
            throw new HornrespAutomationException("Failed to post the All Chart Data export command.");

        var form = WaitForWindow(
            () => FindChildFormByTitle(HornrespWindowMap.ExportAllChartDataFormTitle), _config.TimeoutMs);
        if (form == IntPtr.Zero)
            throw new HornrespAutomationException("The 'Export All Chart Data' form did not appear.");

        // Format combo defaults to txt; just set the name and Save.
        DriveRecordForm(form, Path.GetFileNameWithoutExtension(targetPath), HornrespWindowMap.SaveButtonNames);
    }

    private IntPtr FindChartWindow()
    {
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id))
        {
            if (!w.Visible || !Win32Menu.HasMenu(w.Handle)) continue;
            if (w.Text.Contains(HornrespWindowMap.InputFormTitle, StringComparison.OrdinalIgnoreCase)) continue;
            if (!w.Text.Contains(HornrespWindowMap.MainWindowTitleContains, StringComparison.OrdinalIgnoreCase)) continue;
            if (Win32Menu.FindCommandId(w.Handle, HornrespWindowMap.AllChartDataMenuPath) >= 0)
                return w.Handle;
        }
        return IntPtr.Zero;
    }

    private void TryOpenChartViaWindowMenu()
    {
        int id = Win32Menu.FindCommandId(_formHandle, HornrespWindowMap.AcousticalPowerWindowMenuPath);
        if (id >= 0) Win32Menu.PostCommand(_formHandle, id);
        Thread.Sleep(400);
    }

    /// <summary>
    /// Export the currently-loaded record via File &gt; Export &gt; Hornresp Record into Hornresp's Export
    /// folder, named after <paramref name="targetPath"/>. This is also how the import/export format is
    /// captured. Verified working against Hornresp v60.10.
    /// </summary>
    public void ExportRecord(string targetPath)
    {
        EnsureReady();
        InvokeMenu(HornrespWindowMap.ExportRecordMenuPath);

        var form = WaitForWindow(() => FindChildFormByTitle("Export Hornresp Record"), _config.TimeoutMs);
        if (form == IntPtr.Zero)
            throw new HornrespAutomationException("The 'Export Hornresp Record' form did not appear.");

        DriveRecordForm(form, Path.GetFileNameWithoutExtension(targetPath), HornrespWindowMap.SaveButtonNames);
    }

    public void Dispose()
    {
        try
        {
            if (_weLaunched && _config.KillOnDispose && _process is { HasExited: false })
                _process.Kill();
        }
        catch
        {
            // Never throw from Dispose.
        }
    }

    // ---- helpers ---------------------------------------------------------------------------

    private void EnsureReady()
    {
        if (_process == null || _formHandle == IntPtr.Zero)
            throw new HornrespAutomationException("LaunchOrAttach() must be called before driving Hornresp.");
    }

    private void InvokeMenu(string[] menuPath)
    {
        NativeMethods.BringToFront(_formHandle);
        int id = Win32Menu.FindCommandId(_formHandle, menuPath);
        if (id < 0)
            throw new HornrespAutomationException(
                $"Menu command not found: {string.Join(" > ", menuPath)}. Check HornrespWindowMap (M1a).");
        if (!Win32Menu.PostCommand(_formHandle, id))
            throw new HornrespAutomationException($"Failed to post menu command id {id}.");
    }

    /// <summary>Type the record name into a VB6 record form's text box and click its accept button.</summary>
    private static void DriveRecordForm(IntPtr form, string recordName, IReadOnlyList<string> acceptButtonNames)
    {
        var textBox = Win32Controls.FirstVisibleOfClass(form, "ThunderRT6TextBox")
                      ?? throw new HornrespAutomationException("The record form has no editable name field.");
        Win32Controls.SetText(textBox.Handle, recordName);
        Thread.Sleep(150);

        foreach (var name in acceptButtonNames)
        {
            var btn = Win32Controls.FindByText(form, name);
            if (btn != null)
            {
                Win32Controls.Click(btn.Value.Handle);
                return;
            }
        }
        throw new HornrespAutomationException(
            $"The record form has none of the expected accept buttons: [{string.Join(", ", acceptButtonNames)}].");
    }

    private IntPtr FindChildFormByTitle(string titleContains) =>
        Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id)
            .FirstOrDefault(w => w.Visible && w.Text.Contains(titleContains, StringComparison.OrdinalIgnoreCase))
            .Handle;

    private static IntPtr WaitForWindow(Func<IntPtr> find, int timeoutMs, int pollMs = 150)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var h = find();
            if (h != IntPtr.Zero) return h;
            if (sw.ElapsedMilliseconds >= timeoutMs) return IntPtr.Zero;
            Thread.Sleep(pollMs);
        }
    }
}

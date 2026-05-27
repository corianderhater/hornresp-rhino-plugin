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

        // The real UI is the visible ThunderRT6FormDC form ("Hornresp - Input Parameters"), NOT the
        // ThunderRT6Main shell. Identify it as the window that actually offers File > Import > Hornresp
        // Record — this also waits out the VB6 menu not yet being built on a fresh launch.
        _formHandle = WaitForWindow(FindInputForm, _config.TimeoutMs);

        if (_formHandle == IntPtr.Zero)
            throw new HornrespAutomationException(
                "Could not find the Hornresp input-parameters form (a visible window whose menu offers " +
                "File > Import > Hornresp Record).");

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

        DriveImportForm(form, Path.GetFileNameWithoutExtension(recordFilePath));
    }

    /// <summary>
    /// Drive the "Import Hornresp Record" form: select the file in the list (which enables Open),
    /// click Open, and dismiss any follow-up message box. The Open button is disabled until a list
    /// item is selected, so simply typing the name + clicking Open does not work.
    /// </summary>
    private void DriveImportForm(IntPtr form, string recordName)
    {
        var list = Win32Controls.FirstVisibleOfClass(form, "ThunderRT6ListBox")
                   ?? throw new HornrespAutomationException("The import form has no file list.");

        if (!Win32Controls.ClickListItem(list.Handle, recordName, out var items))
            throw new HornrespAutomationException(
                $"Record '{recordName}' is not in Hornresp's import list. Available: [{string.Join(", ", items)}].");
        Thread.Sleep(250);

        foreach (var name in HornrespWindowMap.OpenButtonNames)
        {
            var btn = Win32Controls.FindByText(form, name);
            if (btn != null)
            {
                Win32Controls.Click(btn.Value.Handle);
                Thread.Sleep(300);
                DismissMessageBox();
                return;
            }
        }
        throw new HornrespAutomationException("The import form has no Open button.");
    }

    /// <summary>Click OK/Yes on a standard message box if one is showing. Returns true if it did.</summary>
    private bool DismissMessageBox()
    {
        var dialog = Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id)
            .FirstOrDefault(w => w.Visible &&
                string.Equals(w.ClassName, HornrespWindowMap.CommonDialogClass, StringComparison.OrdinalIgnoreCase));
        if (dialog.Handle == IntPtr.Zero) return false;

        foreach (var name in new[] { "OK", "&OK", "Yes", "&Yes" })
        {
            var btn = Win32Controls.FindByText(dialog.Handle, name);
            if (btn != null) { Win32Controls.Click(btn.Value.Handle); return true; }
        }
        return false;
    }

    public void Calculate()
    {
        EnsureReady();
        NativeMethods.BringToFront(_formHandle);

        var button = Win32Controls.FindByText(_formHandle, HornrespWindowMap.CalculateButtonText)
                     ?? throw new HornrespAutomationException(
                         $"Could not find the '{HornrespWindowMap.CalculateButtonText}' button on the Hornresp form.");
        Win32Controls.Click(button.Handle);
        Thread.Sleep(700);

        // Calculate can raise informational message boxes (e.g. "Air Chamber Resonances") that block
        // the result chart from opening; dismiss any that appear.
        for (int i = 0; i < 6 && DismissMessageBox(); i++)
            Thread.Sleep(300);
        Thread.Sleep(300);
    }

    public void ExportAllChartData(string targetPath)
    {
        EnsureReady();

        // Calculate auto-opens a chart window (a Schematic Diagram). The schematic can't export curve
        // data, so switch that window to a data chart (Acoustical Power) via its Window menu — only
        // then is File > Export > All Chart Data available.
        IntPtr chart = WaitForWindow(FindChartWindow, _config.TimeoutMs);
        if (chart == IntPtr.Zero)
            throw new HornrespAutomationException("No Hornresp chart window appeared after Calculate.");

        // Switch the chart window to Acoustical Power (a data chart that exports curve data) via its
        // Window menu, then locate the window now offering All Chart Data.
        int acId = Win32Menu.FindCommandId(chart, HornrespWindowMap.AcousticalPowerWindowMenuPath);
        if (acId >= 0) { Win32Menu.PostCommand(chart, acId); Thread.Sleep(400); }

        chart = WaitForWindow(FindExportableChartWindow, _config.TimeoutMs);
        if (chart == IntPtr.Zero)
            throw new HornrespAutomationException(
                "No Hornresp chart window offering 'File > Export > All Chart Data' was found.");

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

    /// <summary>The input-parameters form = the visible window whose menu offers File &gt; Import &gt; Hornresp Record.</summary>
    private IntPtr FindInputForm()
    {
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id))
        {
            if (!w.Visible || !Win32Menu.HasMenu(w.Handle)) continue;
            if (Win32Menu.FindCommandId(w.Handle, HornrespWindowMap.ImportRecordMenuPath) >= 0)
                return w.Handle;
        }
        return IntPtr.Zero;
    }

    /// <summary>Any visible Hornresp chart window — title "Hornresp - …" other than the input form.</summary>
    private IntPtr FindChartWindow()
    {
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id))
        {
            if (!w.Visible || !Win32Menu.HasMenu(w.Handle)) continue;
            if (w.Text.Contains(HornrespWindowMap.InputFormTitle, StringComparison.OrdinalIgnoreCase)) continue;
            if (w.Text.Contains(HornrespWindowMap.MainWindowTitleContains, StringComparison.OrdinalIgnoreCase) &&
                w.Text.Contains('-'))
                return w.Handle;
        }
        return IntPtr.Zero;
    }

    /// <summary>A chart window whose menu offers File &gt; Export &gt; All Chart Data (i.e. a data chart).</summary>
    private IntPtr FindExportableChartWindow()
    {
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)_process!.Id))
        {
            if (!w.Visible || !Win32Menu.HasMenu(w.Handle)) continue;
            if (w.Text.Contains(HornrespWindowMap.InputFormTitle, StringComparison.OrdinalIgnoreCase)) continue;
            if (Win32Menu.FindCommandId(w.Handle, HornrespWindowMap.AllChartDataMenuPath) >= 0)
                return w.Handle;
        }
        return IntPtr.Zero;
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

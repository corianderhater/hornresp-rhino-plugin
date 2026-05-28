using System.Diagnostics;
using System.Globalization;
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
        int halfTimeout = Math.Max(1000, _config.TimeoutMs / 2);
        _formHandle = WaitForWindow(FindInputForm, halfTimeout);

        if (_formHandle == IntPtr.Zero)
        {
            // Likely cause: a previous simulation left a chart window active and the Input Parameters
            // form behind it (or Hornresp hid it). Ask any open Hornresp window's Window > Input
            // Parameters menu to bring the form back, then retry the find.
            RequestInputParametersWindow();
            _formHandle = WaitForWindow(FindInputForm, halfTimeout);
        }

        if (_formHandle == IntPtr.Zero)
            throw new HornrespAutomationException(
                "Could not find the Hornresp input-parameters form (a visible window whose menu offers " +
                "File > Import > Hornresp Record). Tried Window > Input Parameters on existing windows " +
                "but the form did not come forward.");

        NativeMethods.BringToFront(_formHandle);
    }

    /// <summary>
    /// Walk every Hornresp top-level window and post its <c>Window &gt; Input Parameters</c> command;
    /// the first one that has the menu item is enough — Hornresp will surface the Input Parameters
    /// form. Idempotent: harmless when the form is already shown.
    /// </summary>
    private void RequestInputParametersWindow()
    {
        if (_process == null) return;
        foreach (var w in Win32Controls.TopLevelWindowsOfProcess((uint)_process.Id))
        {
            if (!w.Visible || !Win32Menu.HasMenu(w.Handle)) continue;
            int id = Win32Menu.FindCommandId(w.Handle, HornrespWindowMap.InputParametersWindowMenuPath);
            if (id < 0) continue;
            NativeMethods.BringToFront(w.Handle);
            Win32Menu.PostCommand(w.Handle, id);
            Thread.Sleep(200);
            return;
        }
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

    /// <summary>
    /// Open a Hornresp .dat database via File &gt; Open Data File. Drive both the File-Name textbox
    /// AND the listbox click: the Open button uses whatever's in the textbox to identify the file,
    /// while the listbox click is what enables the button if it starts disabled. Doing both makes
    /// the selection unambiguous regardless of any pre-existing dialog state.
    /// </summary>
    public void OpenDataFile(string datNameWithoutExt)
    {
        EnsureReady();

        InvokeMenu(HornrespWindowMap.OpenDataFileMenuPath);

        var form = WaitForWindow(
            () => FindChildFormByTitle(HornrespWindowMap.OpenDataFileFormTitle), _config.TimeoutMs);
        if (form == IntPtr.Zero)
            throw new HornrespAutomationException(
                $"The '{HornrespWindowMap.OpenDataFileFormTitle}' form did not appear.");

        var textBox = Win32Controls.FirstVisibleOfClass(form, "ThunderRT6TextBox")
                      ?? throw new HornrespAutomationException(
                          "The Open Data File form has no File Name textbox.");
        Win32Controls.SetText(textBox.Handle, datNameWithoutExt);
        Thread.Sleep(120);

        var list = Win32Controls.FirstVisibleOfClass(form, "ThunderRT6ListBox")
                   ?? throw new HornrespAutomationException(
                       "The Open Data File form has no file list.");
        if (!Win32Controls.ClickListItem(list.Handle, datNameWithoutExt, out var items))
            throw new HornrespAutomationException(
                $"Data file '{datNameWithoutExt}' is not in Hornresp's Data folder. " +
                $"Available: [{string.Join(", ", items)}].");
        Thread.Sleep(200);

        // Clicking the list item populates the File Name textbox via the form's selChange handler,
        // overwriting what we just typed. Re-set it so the Open button uses the right name.
        Win32Controls.SetText(textBox.Handle, datNameWithoutExt);
        Thread.Sleep(120);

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
        throw new HornrespAutomationException(
            $"The Open Data File form has no Open button (looked for [{string.Join(", ", HornrespWindowMap.OpenButtonNames)}]).");
    }

    /// <summary>Click the input form's &amp;Next button <paramref name="times"/> times.</summary>
    public void NavigateNext(int times)
    {
        EnsureReady();
        if (times <= 0) return;

        NativeMethods.BringToFront(_formHandle);
        var button = Win32Controls.FindByText(_formHandle, HornrespWindowMap.NextButtonText)
                     ?? throw new HornrespAutomationException(
                         $"Could not find the '{HornrespWindowMap.NextButtonText}' button on the Hornresp form.");

        for (int i = 0; i < times; i++)
        {
            Win32Controls.Click(button.Handle);
            Thread.Sleep(200);
            // Hornresp pops "Confirm Changes — Save changes to current record? Yes/No/Cancel" when
            // navigating away from a dirty record. Click Yes via DismissMessageBox so the existing
            // record retains its values and navigation proceeds.
            DismissMessageBox();
            Thread.Sleep(100);
        }
    }

    /// <summary>
    /// Click the input form's &amp;Add button — creates a new record that copies the currently-shown
    /// values, so the next <see cref="PushParameters"/> writes into a fresh record. Also brings
    /// the input form to the foreground first, in case Hornresp is currently showing a chart
    /// window from a previous simulation.
    /// </summary>
    public void ClickAdd()
    {
        EnsureReady();
        NativeMethods.BringToFront(_formHandle);

        var button = Win32Controls.FindByText(_formHandle, HornrespWindowMap.AddButtonText)
                     ?? throw new HornrespAutomationException(
                         $"Could not find the '{HornrespWindowMap.AddButtonText}' button on the Hornresp form.");
        Win32Controls.Click(button.Handle);
        Thread.Sleep(300);
        // If the current record was modified by a previous sim (PushParameters + Calculate), Hornresp
        // pops a "Confirm Changes — Save changes to current record?" dialog. DismissMessageBox clicks
        // Yes; the previous record keeps its values and the new (copied) record is now active.
        DismissMessageBox();
        Thread.Sleep(100);
    }

    /// <summary>
    /// True when the input form's title bar contains <paramref name="templateName"/> — Hornresp's
    /// title is "Hornresp - Input Parameters    &lt;datname&gt;", so this is a cheap way to tell whether
    /// our skeleton .dat is still loaded from a previous run in this Hornresp session.
    /// </summary>
    public bool IsTemplateLoaded(string templateName)
    {
        EnsureReady();
        if (string.IsNullOrWhiteSpace(templateName)) return false;
        string title = Win32Controls.ReadText(_formHandle);
        return title.IndexOf(templateName, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <summary>
    /// Push every parameter from <paramref name="record"/> into the input form's textbox grid via
    /// WM_SETTEXT. The grid is rigid: 10 rows × up-to-4 columns, identified positionally because
    /// the labels (Sd, Bl, Nd, …) are painted on the canvas with no HWND we can search by.
    /// </summary>
    public void PushParameters(HornrespRecord record)
    {
        EnsureReady();

        var rows = ReadParameterRows();
        // 10 = radiation + 4 horn rows + 2 driver rows + 2 chamber rows + comment.
        if (rows.Count < 10)
            throw new HornrespAutomationException(
                $"Expected 10 textbox rows on the input form, found {rows.Count}. " +
                "Form layout may have changed or the wrong record is showing.");

        // [radiation] Ang, Eg, Rg, Fta (the 4th cell is "Cir" in OD mode, "Fta" in TH).
        SetText(rows[0][0], Fmt(record.Radiation.AngPiFactor));
        SetText(rows[0][1], Fmt(record.Radiation.Eg));
        SetText(rows[0][2], Fmt(record.Radiation.Rg));
        SetText(rows[0][3], Fmt(record.Radiation.Fta));

        // [4 horn rows] Each row: throat-area, mouth-area, length, flare. Inactive segments
        // (Length ≤ 0) get skipped so the skeleton's dummy 0.01 values stay put.
        for (int i = 0; i < 4; i++)
        {
            if (i >= record.Segments.Count) break;
            var seg = record.Segments[i];
            if (seg.Length <= 0) continue;

            var row = rows[1 + i];
            SetText(row[0], Fmt(seg.StartArea));
            SetText(row[1], Fmt(seg.EndArea));
            SetText(row[2], Fmt(seg.Length));
            SetText(row[3], Fmt(seg.Flare));
        }

        // [driver row 1] Sd, Cms, Mmd, Re
        SetText(rows[5][0], Fmt(record.Driver.Sd));
        SetText(rows[5][1], Fmt(record.Driver.Cms));
        SetText(rows[5][2], Fmt(record.Driver.Mmd));
        SetText(rows[5][3], Fmt(record.Driver.Re));

        // [driver row 2] Bl, Rms, Le — DON'T touch the 4th cell (it's the Nd / system-type field).
        SetText(rows[6][0], Fmt(record.Driver.Bl));
        SetText(rows[6][1], Fmt(record.Driver.Rms));
        SetText(rows[6][2], Fmt(record.Driver.Le));

        // [chamber row 1] Vrc, Ap, Vtc  (3-column row)
        SetText(rows[7][0], Fmt(record.Chamber.Vrc));
        SetText(rows[7][1], Fmt(record.Chamber.Ap));
        SetText(rows[7][2], Fmt(record.Chamber.Vtc));

        // [chamber row 2] Lrc, Lpt, Atc  (3-column row)
        SetText(rows[8][0], Fmt(record.Chamber.Lrc));
        SetText(rows[8][1], Fmt(record.Chamber.Lpt));
        SetText(rows[8][2], Fmt(record.Chamber.Atc));

        // [comment] single full-width textbox
        SetText(rows[9][0], string.IsNullOrWhiteSpace(record.Comment) ? "Tapped Horn" : record.Comment);
    }

    /// <summary>
    /// Snapshot the input form's textbox grid as rows-of-controls, sorted top-to-bottom then
    /// left-to-right. Rows are formed by clustering on Y (within a small tolerance).
    /// </summary>
    private List<List<Win32Control>> ReadParameterRows()
    {
        var textboxes = Win32Controls.Enumerate(_formHandle)
            .Where(c => c.Visible && c.ClassName == HornrespWindowMap.TextBoxClassName)
            .OrderBy(c => c.Y).ThenBy(c => c.X)
            .ToList();

        const int rowTolerancePx = 10;
        var rows = new List<List<Win32Control>>();
        foreach (var t in textboxes)
        {
            if (rows.Count == 0 || Math.Abs(rows[^1][0].Y - t.Y) > rowTolerancePx)
                rows.Add(new List<Win32Control>());
            rows[^1].Add(t);
        }
        foreach (var row in rows) row.Sort((a, b) => a.X.CompareTo(b.X));
        return rows;
    }

    private static void SetText(Win32Control control, string value) =>
        Win32Controls.SetText(control.Handle, value);

    /// <summary>Hornresp-style number: 2 dp, E-notation for very small / very large magnitudes.</summary>
    private static string Fmt(double v)
    {
        if (v == 0) return "0.00";
        double a = Math.Abs(v);
        if (a < 0.01 || a >= 1e6)
            return v.ToString("0.00E+00", CultureInfo.InvariantCulture);
        return v.ToString("0.00", CultureInfo.InvariantCulture);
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

    /// <summary>
    /// Poll <paramref name="find"/> until it returns a non-zero handle, the timeout expires, or
    /// (critically) the Hornresp process exits — if Hornresp crashes mid-automation there is no
    /// point waiting the full timeout on a process that is gone, so we fail fast and the worker
    /// surfaces the error to the GH log immediately.
    /// </summary>
    private IntPtr WaitForWindow(Func<IntPtr> find, int timeoutMs, int pollMs = 150)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            // Fast-fail if Hornresp died: nothing the caller could be waiting for can appear now.
            if (_process is { HasExited: true })
                throw new HornrespAutomationException(
                    $"Hornresp (PID {_process.Id}) exited with code {_process.ExitCode} mid-automation. " +
                    "It probably crashed on a parameter Hornresp rejected — check the values pushed " +
                    "to the form against the th18 / tappedhornsample skeleton.");

            var h = find();
            if (h != IntPtr.Zero) return h;
            if (sw.ElapsedMilliseconds >= timeoutMs) return IntPtr.Zero;
            Thread.Sleep(pollMs);
        }
    }
}

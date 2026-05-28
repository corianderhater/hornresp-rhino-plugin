using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Automation;

/// <summary>
/// Verified Hornresp (v60.10) GUI identifiers, captured with the AutomationSpike inspect/menu/children
/// probes (see <c>docs/window-map.md</c>).
///
/// <para>Key facts that shape the automation strategy:</para>
/// <list type="bullet">
/// <item>Hornresp is a VB6 app; UI Automation sees the main window as an empty pane. So the main form
/// is driven with the classic Win32 menu API and child-window controls, NOT UIA descendant search.</item>
/// <item>The real UI is the <c>ThunderRT6FormDC</c> form titled "Hornresp - Input Parameters" (visible
/// + has a Win32 menu) — NOT the <c>ThunderRT6Main</c> shell that <c>MainWindowHandle</c>/UIA return.</item>
/// <item>Common dialogs (Open/Save, class "#32770") ARE standard Win32 and remain UIA-visible.</item>
/// </list>
/// </summary>
public static class HornrespWindowMap
{
    /// <summary>Process name (without extension) for attach-by-name.</summary>
    public const string ProcessName = "Hornresp";

    /// <summary>Substring common to all Hornresp window titles (e.g. "Hornresp - Acoustical Power").</summary>
    public const string MainWindowTitleContains = "Hornresp";

    /// <summary>Window class of the VB6 form that hosts the real UI (menu + parameter controls).</summary>
    public const string FormClassName = "ThunderRT6FormDC";

    /// <summary>Caption of the Calculate command button on the input-parameters form.</summary>
    public const string CalculateButtonText = "Calculate";

    /// <summary>Caption of the &amp;Next button on the input-parameters form — advances to the next record.</summary>
    public const string NextButtonText = "Next";

    /// <summary>Caption of the &amp;Add button on the input-parameters form — creates a new record copying the current values.</summary>
    public const string AddButtonText = "Add";

    /// <summary>VB6 class of the textbox controls on the input form (the parameter grid + comment field).</summary>
    public const string TextBoxClassName = "ThunderRT6TextBox";

    /// <summary>VB6 class of the picture-box canvas that backs the input form.</summary>
    public const string PictureBoxClassName = "ThunderRT6PictureBoxDC";

    /// <summary>
    /// Menu text path to File &gt; Open… (loads a Hornresp .dat database). The menu item reads
    /// "Open…"; <see cref="Win32Menu.FindCommandId"/> strips the trailing ellipsis, so we use "Open".
    /// </summary>
    public static readonly string[] OpenDataFileMenuPath = { "File", "Open" };

    /// <summary>Title of the "Open Data File" VB6 form (listbox + name field + Open button).</summary>
    public const string OpenDataFileFormTitle = "Open Data File";

    /// <summary>Menu text path to File &gt; Import &gt; Hornresp Record (verified command id 17).</summary>
    public static readonly string[] ImportRecordMenuPath = { "File", "Import", "Hornresp Record" };

    /// <summary>Menu text path to File &gt; Export &gt; Hornresp Record (verified command id 20).</summary>
    public static readonly string[] ExportRecordMenuPath = { "File", "Export", "Hornresp Record" };

    /// <summary>Menu text path to Tools &gt; Frequency Range &gt; 10 - 20000 Hz (verified command id 106).</summary>
    public static readonly string[] FrequencyRange10To20kMenuPath = { "Tools", "Frequency Range", "10 - 20000 Hz" };

    /// <summary>
    /// Menu path to a result chart window's File &gt; Export &gt; All Chart Data — exports EVERY curve
    /// (SPL, impedance + phase, displacement, group delay, …) to one tab/comma-delimited file with a
    /// header row. Available on chart windows (2–8), NOT on the Input Parameters form.
    /// </summary>
    public static readonly string[] AllChartDataMenuPath = { "File", "Export", "All Chart Data" };

    /// <summary>Input-form Window menu entry that opens the Acoustical Power chart (post-Calculate).</summary>
    public static readonly string[] AcousticalPowerWindowMenuPath = { "Window", "Acoustical Power" };

    /// <summary>
    /// Window menu entry that brings the Input Parameters form to the foreground. Available on every
    /// Hornresp top-level window — used after a previous simulation left a chart window active and
    /// the Input Parameters form behind / hidden.
    /// </summary>
    public static readonly string[] InputParametersWindowMenuPath = { "Window", "Input Parameters" };

    /// <summary>Title of the input-parameters form (excluded when locating a chart window).</summary>
    public const string InputFormTitle = "Input Parameters";

    /// <summary>Title of the custom "Export All Chart Data" VB6 form.</summary>
    public const string ExportAllChartDataFormTitle = "Export All Chart Data";

    /// <summary>Title of the custom "Export Hornresp Record" VB6 form.</summary>
    public const string ExportRecordFormTitle = "Export Hornresp Record";

    /// <summary>Title of the custom "Import Hornresp Record" VB6 form.</summary>
    public const string ImportRecordFormTitle = "Import Hornresp Record";

    // Standard Win32 common-dialog class for Open/Save-As.
    public const string CommonDialogClass = "#32770";

    public static readonly string[] ConfirmButtonNames = { "Yes", "OK", "&Yes" };
    public static readonly string[] OpenButtonNames = { "Open", "&Open" };
    public static readonly string[] SaveButtonNames = { "Save", "&Save" };

    /// <summary>
    /// ⚠️ OPEN QUESTION (see docs/window-map.md): the File &gt; Export menu only exports the record or
    /// an AkAbak script — it does NOT export the SPL/impedance/phase/displacement result curves. Those
    /// are produced from result windows that appear after Calculate (likely via the Loudspeaker Wizard,
    /// id 50, or the chart windows). The exact trigger + file format still need to be captured by
    /// driving Calculate and inspecting the resulting windows.
    /// </summary>
    public static string ExportMenuDescription(ExportType type) => type switch
    {
        ExportType.Spl => "SPL response",
        ExportType.Impedance => "Electrical impedance",
        ExportType.Phase => "Phase response",
        ExportType.Displacement => "Diaphragm displacement",
        _ => type.ToString(),
    };
}

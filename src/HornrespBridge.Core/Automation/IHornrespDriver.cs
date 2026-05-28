using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Automation;

/// <summary>
/// Drives a single Hornresp instance through its GUI: import a record, calculate, export results.
/// Implementations are not thread-safe; use one per simulation run, guarded by a process-wide mutex.
/// </summary>
public interface IHornrespDriver : IDisposable
{
    /// <summary>Attach to a running Hornresp, or launch one, and bring its main window to front.</summary>
    void LaunchOrAttach();

    /// <summary>Import a record file (already written by the serializer) via File &gt; Import.</summary>
    void ImportRecord(string recordFilePath);

    /// <summary>
    /// Open a Hornresp .dat database via File &gt; Open Data File. Used to load a skeleton database
    /// that already has the required system type (e.g. Tapped Horn) selected, since the text Import
    /// format does not encode the topology selector.
    /// </summary>
    /// <param name="datNameWithoutExt">
    /// File name (no extension, no folder) — the Open Data File form only lists files in Hornresp's
    /// own Data folder.
    /// </param>
    void OpenDataFile(string datNameWithoutExt);

    /// <summary>Click the input form's &amp;Next button N times to advance through the loaded records.</summary>
    void NavigateNext(int times);

    /// <summary>
    /// Click the input form's &amp;Add button — creates a new record that copies the currently-shown
    /// values. Use before <see cref="PushParameters"/> so each simulation writes into a fresh
    /// record instead of overwriting an existing one.
    /// </summary>
    void ClickAdd();

    /// <summary>
    /// True when the Hornresp Input Parameters form's title bar already shows
    /// <paramref name="templateName"/> — i.e. our skeleton .dat is loaded from a previous run,
    /// so the next simulation can skip the File &gt; Open and Next navigation.
    /// </summary>
    bool IsTemplateLoaded(string templateName);

    /// <summary>
    /// Push every parameter from <paramref name="record"/> into the input form's textbox grid via
    /// WM_SETTEXT — no text-Import file involved. Skips inactive horn segments (Length ≤ 0) so the
    /// skeleton's dummy values are preserved. Leaves the system-type field (Nd cell) alone.
    /// </summary>
    void PushParameters(Model.HornrespRecord record);

    /// <summary>Trigger a calculation and block (with timeout) until it completes.</summary>
    void Calculate();

    /// <summary>
    /// Export every result curve to <paramref name="targetPath"/> via a chart window's
    /// File &gt; Export &gt; All Chart Data. One file contains all curves.
    /// </summary>
    void ExportAllChartData(string targetPath);
}

/// <summary>Raised when a required Hornresp UI element cannot be found or driven.</summary>
public sealed class HornrespAutomationException : Exception
{
    public HornrespAutomationException(string message, Exception? inner = null)
        : base(message, inner) { }
}

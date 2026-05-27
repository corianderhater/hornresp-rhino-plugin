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

namespace HornrespBridge.Core.Model;

/// <summary>
/// A Hornresp result curve that can be exported via File &gt; Export.
/// Each value maps to a separate Export menu action (see <see cref="Automation.HornrespWindowMap"/>).
/// </summary>
public enum ExportType
{
    /// <summary>Sound pressure level (dB) vs frequency. Hornresp also emits phase in this file.</summary>
    Spl,

    /// <summary>Electrical impedance magnitude (ohms) + phase vs frequency.</summary>
    Impedance,

    /// <summary>Acoustic phase response (degrees) vs frequency.</summary>
    Phase,

    /// <summary>Diaphragm displacement vs frequency (stand-in for "other" exportable curves).</summary>
    Displacement,
}

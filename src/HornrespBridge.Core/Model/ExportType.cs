namespace HornrespBridge.Core.Model;

/// <summary>
/// A Hornresp result curve. Each value corresponds to one of Hornresp's chart windows (numbered 3-8
/// in its Window menu — Input Parameters and Schematic Diagram are not data charts so they have no
/// entry here). All of them are present as columns in a single "All Chart Data" export.
/// </summary>
public enum ExportType
{
    /// <summary>Sound pressure level (dB) vs frequency — labelled "Acoustical Power" in Hornresp's chart.</summary>
    Spl,

    /// <summary>Electrical impedance magnitude (ohms) + phase vs frequency.</summary>
    Impedance,

    /// <summary>Acoustic phase response (degrees) vs frequency.</summary>
    Phase,

    /// <summary>Diaphragm displacement (mm) vs frequency.</summary>
    Displacement,

    /// <summary>Normalised acoustical impedance magnitude vs frequency (Za column).</summary>
    AcousticalImpedance,

    /// <summary>Group delay (milliseconds) vs frequency.</summary>
    GroupDelay,
}

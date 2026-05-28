namespace HornrespBridge.Core.Model;

/// <summary>
/// Hornresp loudspeaker system topology. The text Import format always loads as
/// <see cref="Od"/> (the default — "Offset Driver", labelled "Nd" in the Input Parameters form);
/// other topologies are reached by cycling the same on-form label with double-clicks.
/// </summary>
public enum SystemType
{
    /// <summary>Offset Driver — Hornresp's default; the label on the form reads "Nd".</summary>
    Od,

    /// <summary>Tapped Horn — reached from OD by 5 double-clicks on the "Nd" label.</summary>
    Th,
}

namespace HornrespBridge.Core.Model;

/// <summary>
/// Flare profile of a single horn segment. Hornresp uses short tokens (e.g. "Con", "Exp")
/// in its record file; the exact token set/values must be confirmed in M1a window-map capture.
/// </summary>
public enum SegmentShape
{
    /// <summary>Conical.</summary>
    Con,
    /// <summary>Exponential.</summary>
    Exp,
    /// <summary>Parabolic.</summary>
    Par,
    /// <summary>Hyperbolic / hyperbolic-exponential.</summary>
    Hyp,
}

/// <summary>
/// One axial horn segment, defined by its throat/mouth areas, length, flare parameter and shape.
/// A Hornresp record holds up to four segments (areas S1..S5, lengths L12..L45, flares F12..F45).
/// </summary>
public sealed class HornSegment
{
    /// <summary>Throat (start) area, cm². Corresponds to S1/S2/S3/S4 for segments 1..4.</summary>
    public double StartArea { get; init; }

    /// <summary>Mouth (end) area, cm². Corresponds to S2/S3/S4/S5 for segments 1..4.</summary>
    public double EndArea { get; init; }

    /// <summary>Axial length, cm. Corresponds to L12/L23/L34/L45.</summary>
    public double Length { get; init; }

    /// <summary>Flare parameter (F12..F45): cutoff frequency or T-parameter depending on shape.</summary>
    public double Flare { get; init; }

    public SegmentShape Shape { get; init; } = SegmentShape.Exp;
}

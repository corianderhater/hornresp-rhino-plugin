namespace HornrespBridge.Core.Model;

/// <summary>
/// Rear/throat chamber and port parameters. All values default to 0 (chamber/port disabled),
/// matching a plain horn with no chambers.
/// </summary>
public sealed class ChamberParameters
{
    /// <summary>Rear chamber volume, litres.</summary>
    public double Vrc { get; init; }

    /// <summary>Rear chamber average length, cm.</summary>
    public double Lrc { get; init; }

    /// <summary>Throat chamber volume, cc.</summary>
    public double Vtc { get; init; }

    /// <summary>Throat chamber average cross-sectional area, cm².</summary>
    public double Atc { get; init; }

    /// <summary>Port cross-sectional area, cm².</summary>
    public double Ap { get; init; }

    /// <summary>Port length, cm.</summary>
    public double Lpt { get; init; }

    public static ChamberParameters None() => new();
}

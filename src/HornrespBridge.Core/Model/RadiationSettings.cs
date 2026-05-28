namespace HornrespBridge.Core.Model;

/// <summary>
/// Amplifier drive and acoustic radiation settings for a Hornresp record.
/// </summary>
public sealed class RadiationSettings
{
    /// <summary>
    /// Radiation solid angle as a multiple of Pi (Hornresp shows "0.5 x Pi", "1.0 x Pi", "2.0 x Pi",
    /// "4.0 x Pi"). 2.0 = half-space, the usual default.
    /// </summary>
    public double AngPiFactor { get; init; } = 2.0;

    /// <summary>Amplifier open-circuit RMS drive voltage, volts. 2.83 V = 1 W into 8 Ω.</summary>
    public double Eg { get; init; } = 2.83;

    /// <summary>Amplifier / generator output resistance, ohms.</summary>
    public double Rg { get; init; }

    /// <summary>Number of identical drivers in the configuration.</summary>
    public int Nd { get; init; } = 1;

    /// <summary>
    /// "Fta" — the rightmost textbox in the radiation row when the system type is Tapped Horn
    /// (in OD mode the same slot is labelled "Cir"). Tapped-horn throat absorption coefficient.
    /// Ignored on the OD path; pushed to the form on the TH path.
    /// </summary>
    public double Fta { get; init; }

    public static RadiationSettings Default() => new();
}

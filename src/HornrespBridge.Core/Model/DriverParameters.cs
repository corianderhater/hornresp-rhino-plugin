namespace HornrespBridge.Core.Model;

/// <summary>
/// Driver (Thiele/Small) parameters as used by a Hornresp record.
/// Units follow Hornresp's GUI: Sd in cm², Cms in m/N, Mmd in g, Le in mH, Bl in T·m, Re/Rms in SI.
/// Field order/units were confirmed against <c>Drivers\*.txt</c> on a real install.
/// </summary>
public sealed class DriverParameters
{
    public string? Name { get; init; }

    // Core T/S parameters (first occurrence in the driver file).
    public double Sd { get; init; }
    public double Bl { get; init; }
    public double Cms { get; init; }
    public double Rms { get; init; }
    public double Mmd { get; init; }
    public double Le { get; init; }
    public double Re { get; init; }

    // Advanced lossy-inductance model (second block in the driver file; default 0 = disabled).
    public double RePrime { get; init; }
    public double Leb { get; init; }
    public double Le2 { get; init; }
    public double Ke { get; init; }
    public double Rss { get; init; }
    public bool LossyLe { get; init; }

    /// <summary>Hornresp's built-in "Default Driver" values (from <c>Drivers\# Default Driver.txt</c>).</summary>
    public static DriverParameters Default() => new()
    {
        Name = "Default Driver",
        Sd = 350.00,
        Bl = 18.00,
        Cms = 4.00E-04,
        Rms = 4.00,
        Mmd = 20.00,
        Le = 1.00,
        Re = 6.00,
    };
}

using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using Xunit;

namespace HornrespBridge.Core.Tests;

public class ChartDataParserTests
{
    [Theory]
    [InlineData("all_chart_data.txt")] // tab-delimited
    [InlineData("all_chart_data.csv")] // comma-delimited
    public void Parses_all_curves_from_real_export(string fileName)
    {
        var set = ChartDataParser.ParseFile(SamplePaths.Export(fileName));

        // One export yields SPL, impedance, phase and displacement curves.
        Assert.NotNull(set.Get(ExportType.Spl));
        Assert.NotNull(set.Get(ExportType.Impedance));
        Assert.NotNull(set.Get(ExportType.Phase));
        Assert.NotNull(set.Get(ExportType.Displacement));

        var spl = set.Get(ExportType.Spl)!;
        Assert.True(spl.Points.Count > 300);             // log-spaced 10 Hz–20 kHz
        Assert.Equal(10.0, spl.Points[0].Frequency, 3);
        Assert.Equal(20000.0, spl.Points[^1].Frequency, 1);
        Assert.Equal(53.256213, spl.Points[0].Magnitude, 4); // first SPL value
        Assert.True(spl.HasPhase);                            // SPL carries CPhase

        // Impedance magnitude (Ze) + phase (ZePhase).
        var imp = set.Get(ExportType.Impedance)!;
        Assert.Equal(12.525718, imp.Points[0].Magnitude, 4);
        Assert.True(imp.HasPhase);
        Assert.Equal(60.854874, imp.Points[0].Phase!.Value, 4);

        // Displacement (Xd) — header has a trailing space that must be trimmed.
        var disp = set.Get(ExportType.Displacement)!;
        Assert.Equal(1.402293, disp.Points[0].Magnitude, 4);
    }
}

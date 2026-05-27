using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using Xunit;

namespace HornrespBridge.Core.Tests;

public class ExportResultParserTests
{
    [Fact]
    public void Parses_three_column_tab_delimited_and_skips_headers()
    {
        var lines = new[]
        {
            "* Hornresp SPL export",
            "Freq\tSPL\tPhase",   // text header → skipped
            "10.0\t85.1\t-12.3",
            "100.0\t95.4\t-3.1",
            "20000.0\t98.2\t5.0",
        };

        var curve = ExportResultParser.Parse(lines, ExportType.Spl);

        Assert.Equal(3, curve.Points.Count);
        Assert.True(curve.HasPhase);
        Assert.Equal(10.0, curve.Points[0].Frequency, 3);
        Assert.Equal(20000.0, curve.Points[2].Frequency, 3);
        Assert.Equal(-12.3, curve.Points[0].Phase!.Value, 3);
    }

    [Fact]
    public void Parses_two_columns_and_scientific_notation_without_phase()
    {
        var lines = new[] { "1.00E+01 1.5E-3", "2.00E+01 2.5E-3" };

        var curve = ExportResultParser.Parse(lines, ExportType.Displacement);

        Assert.Equal(2, curve.Points.Count);
        Assert.False(curve.HasPhase);
        Assert.Equal(10.0, curve.Points[0].Frequency, 6);
        Assert.Equal(0.0015, curve.Points[0].Magnitude, 9);
    }

    [Fact]
    public void Ignores_blank_and_comment_lines()
    {
        var lines = new[] { "", "# a comment", "  ", "50\t90", "60\t91" };

        var curve = ExportResultParser.Parse(lines, ExportType.Impedance);

        Assert.Equal(2, curve.Points.Count);
    }
}

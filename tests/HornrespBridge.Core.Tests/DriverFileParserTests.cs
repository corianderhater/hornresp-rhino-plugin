using HornrespBridge.Core.Io;
using Xunit;

namespace HornrespBridge.Core.Tests;

public class DriverFileParserTests
{
    [Fact]
    public void Parses_core_params_taking_first_occurrence_of_duplicate_keys()
    {
        var d = DriverFileParser.ParseFile(SamplePaths.Driver("BC 18DS115_8O.txt"));

        Assert.Equal("BC 18DS115_8O", d.Name);
        Assert.Equal(1210.0, d.Sd, 3);
        Assert.Equal(39.0, d.Bl, 3);
        Assert.Equal(83.0E-06, d.Cms, 12);
        Assert.Equal(14.47, d.Rms, 3);
        Assert.Equal(300.8, d.Mmd, 3);
        Assert.Equal(3.85, d.Le, 3);   // first Le, NOT the advanced 0.00 further down
        Assert.Equal(5.0, d.Re, 3);
        Assert.Equal(0.0, d.Le2, 9);   // second Le (advanced lossy-inductance block) is 0
    }

    [Fact]
    public void Tolerates_spaced_equals_in_default_driver()
    {
        var d = DriverFileParser.ParseFile(SamplePaths.Driver("# Default Driver.txt"));

        Assert.Equal("Default Driver", d.Name);
        Assert.Equal(350.0, d.Sd, 3);
        Assert.Equal(18.0, d.Bl, 3);
        Assert.Equal(4.00E-04, d.Cms, 12);
        Assert.Equal(6.0, d.Re, 3);
    }
}

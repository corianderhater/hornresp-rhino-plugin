using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using Xunit;

namespace HornrespBridge.Core.Tests;

public class HornrespImportSerializerTests
{
    // A record reconstructed from samples/import/default_record.txt (Hornresp v60.10 default).
    private static HornrespRecord CapturedDefault() => new()
    {
        RecordId = 55,
        Comment = "Default horn loudspeaker parameters",
        Driver = new DriverParameters { Sd = 350, Bl = 18, Cms = 4.00E-04, Rms = 4, Mmd = 20, Le = 1, Re = 6 },
        Segments = new[]
        {
            new HornSegment { StartArea = 80,  EndArea = 350,  Length = 60, Flare = 0,     Shape = SegmentShape.Con },
            new HornSegment { StartArea = 350, EndArea = 2400, Length = 75, Flare = 70.27, Shape = SegmentShape.Exp },
        },
        Chamber = new ChamberParameters { Vrc = 14, Lrc = 16, Vtc = 900, Atc = 350 },
        Radiation = new RadiationSettings { AngPiFactor = 0.5, Eg = 2.83, Rg = 0, Nd = 1 },
    };

    [Fact]
    public void Emits_captured_sectioned_format()
    {
        var text = new HornrespImportSerializer().ToImportText(CapturedDefault());

        Assert.Contains("|RADIATION, SOURCE AND MOUTH PARAMETER VALUES:", text);
        Assert.Contains("Ang = 0.5 x Pi", text);
        Assert.Contains("Comment = Default horn loudspeaker parameters", text);

        // Driver section uses "Key = Value" with E-notation for small magnitudes.
        Assert.Contains("Sd = 350.00", text);
        Assert.Contains("Cms = 4.00E-04", text);
        Assert.Contains("Nd = 1", text);

        // Unmodelled sections are present at defaults, so the record is complete/importable.
        Assert.Contains("|STATUS FLAGS:", text);
        Assert.Contains("Vrc = 14.00", text);
        Assert.Contains("Vtc = 900.00", text);
    }

    [Fact]
    public void Horn_segment_length_line_uses_flare_shape_token_as_key()
    {
        var text = new HornrespImportSerializer().ToImportText(CapturedDefault());

        // Segment 1: S1/S2, conical length under "Con", flare under F12.
        Assert.Contains("S1 = 80.00", text);
        Assert.Contains("S2 = 350.00", text);
        Assert.Contains("Con = 60.00", text);
        Assert.Contains("F12 = 0.00", text);

        // Segment 2: exponential.
        Assert.Contains("S3 = 2400.00", text);
        Assert.Contains("Exp = 75.00", text);
        Assert.Contains("F23 = 70.27", text);

        // Unused segment 3 uses the plain L34 key (no shape).
        Assert.Contains("L34 = 0.00", text);
    }
}

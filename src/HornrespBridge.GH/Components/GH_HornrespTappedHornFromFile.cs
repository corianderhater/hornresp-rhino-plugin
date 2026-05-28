using Grasshopper.Kernel;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Assembles a Tapped-Horn <see cref="HornrespRecord"/> using driver T/S parameters parsed from a
/// Hornresp <c>Drivers\*.txt</c> file, instead of seven separate numeric inputs. Otherwise
/// equivalent to <see cref="GH_HornrespTappedHorn"/>.
/// </summary>
public sealed class GH_HornrespTappedHornFromFile : GH_Component
{
    public GH_HornrespTappedHornFromFile()
        : base("Tapped Horn from File (Hornresp)", "HrTHF",
               "Build a Tapped-Horn Hornresp record using a Hornresp driver (.txt) file for the T/S " +
               "parameters. Wire into Simulate (Hornresp).",
               "Hornresp", "Model")
    {
    }

    public override Guid ComponentGuid => new("c7d2f1a9-3b48-4e6d-9f02-2a8e5b71d34c");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        // Driver (0) — single path replaces Sd/Bl/Cms/Rms/Mmd/Le/Re.
        pManager.AddTextParameter("Driver Path", "DrvP",
            "Full path to a Hornresp driver .txt file (e.g. Drivers\\BC 18DS115_8O.txt)",
            GH_ParamAccess.item);

        // Radiation (1..4) — half-space loading; Fta is the TH-specific 4th radiation cell.
        pManager.AddNumberParameter("Ang", "Ang", "Radiation angle as a multiple of Pi (0.5 = eighth-space, 2.0 = half-space)", GH_ParamAccess.item, 2.0);
        pManager.AddNumberParameter("Eg", "Eg", "Drive voltage (V); 2.83 V = 1 W / 8 Ω", GH_ParamAccess.item, 2.83);
        pManager.AddNumberParameter("Rg", "Rg", "Generator output resistance (Ω)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("Fta", "Fta", "Tapped-horn throat absorption coefficient (radiation row, rightmost cell)", GH_ParamAccess.item, 6.47);

        // Horn segment areas S1..S5 (5..9)
        pManager.AddNumberParameter("S1", "S1", "Throat area at the driver's rear (cm²)", GH_ParamAccess.item, 668.0);
        pManager.AddNumberParameter("S2", "S2", "Segment 1 mouth / segment 2 throat area (cm²)", GH_ParamAccess.item, 395.0);
        pManager.AddNumberParameter("S3", "S3", "Segment 2 mouth / segment 3 throat area (cm²)", GH_ParamAccess.item, 700.0);
        pManager.AddNumberParameter("S4", "S4", "Segment 3 mouth / segment 4 throat area (cm²)", GH_ParamAccess.item, 1682.86);
        pManager.AddNumberParameter("S5", "S5", "Segment 4 mouth area (cm²)", GH_ParamAccess.item, 2734.50);

        // Horn segment lengths L12..L45 (10..13)
        pManager.AddNumberParameter("L12", "L12", "Segment 1 length (cm)", GH_ParamAccess.item, 21.57);
        pManager.AddNumberParameter("L23", "L23", "Segment 2 length (cm)", GH_ParamAccess.item, 22.0);
        pManager.AddNumberParameter("L34", "L34", "Segment 3 length (cm)", GH_ParamAccess.item, 250.0);
        pManager.AddNumberParameter("L45", "L45", "Segment 4 length (cm)", GH_ParamAccess.item, 50.0);

        // Horn segment flares F12..F45 (14..17) — 0 for parabolic / conical
        pManager.AddNumberParameter("F12", "F12", "Segment 1 flare parameter (0 for parabolic / conical)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F23", "F23", "Segment 2 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F34", "F34", "Segment 3 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F45", "F45", "Segment 4 flare parameter", GH_ParamAccess.item, 0.0);

        // Shape (18)
        pManager.AddTextParameter("Shape", "Shp",
            "Segment flare shape: Con (conical), Exp (exponential), Par (parabolic), Hyp (hyperbolic)",
            GH_ParamAccess.item, "Par");

        // Template (19)
        pManager.AddTextParameter("Template", "Tpl",
            "Hornresp .dat file (no extension) containing a TH-configured record to open before pushing parameters",
            GH_ParamAccess.item, "aatap");

        // Metadata (20..21) — Comment is optional; falls back to the driver file's Name.
        pManager.AddTextParameter("Comment", "C",
            "Record comment / name. If empty, the driver file's Name is used.",
            GH_ParamAccess.item, "");
        pManager.AddIntegerParameter("Record ID", "ID", "Record identifier", GH_ParamAccess.item, 1);
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Record", "R", "Assembled Tapped-Horn Hornresp record", GH_ParamAccess.item);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        string driverPath = "";
        double ang = 2.0, eg = 2.83, rg = 0, fta = 6.47;
        var s = new double[5];
        var l = new double[4];
        var f = new double[4];
        string shapeText = "Par";
        string template = "aatap";
        string comment = "";
        int recordId = 1;

        if (!DA.GetData(0, ref driverPath) || string.IsNullOrWhiteSpace(driverPath))
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Driver Path is required.");
            return;
        }
        if (!System.IO.File.Exists(driverPath))
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Driver file not found: {driverPath}");
            return;
        }

        DA.GetData(1, ref ang); DA.GetData(2, ref eg); DA.GetData(3, ref rg); DA.GetData(4, ref fta);
        DA.GetData(5, ref s[0]); DA.GetData(6, ref s[1]); DA.GetData(7, ref s[2]);
        DA.GetData(8, ref s[3]); DA.GetData(9, ref s[4]);
        DA.GetData(10, ref l[0]); DA.GetData(11, ref l[1]); DA.GetData(12, ref l[2]); DA.GetData(13, ref l[3]);
        DA.GetData(14, ref f[0]); DA.GetData(15, ref f[1]); DA.GetData(16, ref f[2]); DA.GetData(17, ref f[3]);
        DA.GetData(18, ref shapeText);
        DA.GetData(19, ref template);
        DA.GetData(20, ref comment); DA.GetData(21, ref recordId);

        DriverParameters driver;
        try
        {
            driver = DriverFileParser.ParseFile(driverPath);
        }
        catch (Exception ex)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Failed to parse driver file: {ex.Message}");
            return;
        }

        if (!TryParseShape(shapeText, out var shape))
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                $"Unknown shape '{shapeText}', falling back to Par.");
            shape = SegmentShape.Par;
        }

        var segments = new List<HornSegment>();
        for (int i = 0; i < 4; i++)
        {
            if (l[i] <= 0) continue;
            segments.Add(new HornSegment
            {
                StartArea = s[i],
                EndArea = s[i + 1],
                Length = l[i],
                Flare = f[i],
                Shape = shape,
            });
        }

        if (segments.Count == 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                "No horn segments: set at least L12 > 0. The record has no horn.");

        string finalComment = !string.IsNullOrWhiteSpace(comment)
            ? comment
            : !string.IsNullOrWhiteSpace(driver.Name) ? driver.Name! : "Tapped Horn";

        var record = new HornrespRecord
        {
            RecordId = recordId,
            Comment = finalComment,
            SystemType = SystemType.Th,
            TappedHornTemplate = string.IsNullOrWhiteSpace(template) ? "aatap" : template,
            Driver = driver,
            Segments = segments,
            Chamber = ChamberParameters.None(),
            Radiation = new RadiationSettings { AngPiFactor = ang, Eg = eg, Rg = rg, Fta = fta, Nd = 1 },
        };

        DA.SetData(0, new GH_HornrespRecordGoo(record));
    }

    private static bool TryParseShape(string s, out SegmentShape shape)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "con": shape = SegmentShape.Con; return true;
            case "exp": shape = SegmentShape.Exp; return true;
            case "par": shape = SegmentShape.Par; return true;
            case "hyp": shape = SegmentShape.Hyp; return true;
            default: shape = SegmentShape.Par; return false;
        }
    }
}

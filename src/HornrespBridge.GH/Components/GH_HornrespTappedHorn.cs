using Grasshopper.Kernel;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Assembles a Tapped-Horn (TH) <see cref="HornrespRecord"/>. Same horn-segment ladder as the OD
/// record, but flagged <see cref="SystemType.Th"/> so <c>Simulate (Hornresp)</c> will switch the
/// imported record to TH on the Input Parameters form before calculating (Hornresp's text Import
/// always loads as OD; the topology is selected by double-clicking the "Nd" label).
///
/// <para>TH topology: driver's rear into S1, segments chain to the mouth at S5, no separate rear or
/// throat chamber — Vrc/Lrc/Vtc/Atc/Ap/Lpt are not surfaced.</para>
/// </summary>
public sealed class GH_HornrespTappedHorn : GH_Component
{
    public GH_HornrespTappedHorn()
        : base("Tapped Horn (Hornresp)", "HrTH",
               "Build a Tapped-Horn Hornresp record. Wire into Simulate (Hornresp); " +
               "the simulator switches Hornresp to TH after import via the 'Nd' label cycle.",
               "Hornresp", "Model")
    {
    }

    public override Guid ComponentGuid => new("a4b6e5d2-9f1c-4e07-9c3a-7d1f8b2a04e1");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        // Driver T/S — defaults from the th18 record (BC 18DS115_8O) (0..6)
        pManager.AddNumberParameter("Sd", "Sd", "Piston area (cm²)", GH_ParamAccess.item, 1210.0);
        pManager.AddNumberParameter("Bl", "Bl", "Force factor (T·m)", GH_ParamAccess.item, 39.0);
        pManager.AddNumberParameter("Cms", "Cms", "Suspension compliance (m/N)", GH_ParamAccess.item, 8.30E-05);
        pManager.AddNumberParameter("Rms", "Rms", "Mechanical resistance (N·s/m)", GH_ParamAccess.item, 14.47);
        pManager.AddNumberParameter("Mmd", "Mmd", "Diaphragm mass (g)", GH_ParamAccess.item, 300.80);
        pManager.AddNumberParameter("Le", "Le", "Voice-coil inductance (mH)", GH_ParamAccess.item, 3.85);
        pManager.AddNumberParameter("Re", "Re", "Voice-coil DC resistance (Ω)", GH_ParamAccess.item, 5.0);

        // Radiation (7..10) — half-space loading; Fta is the TH-specific 4th radiation cell.
        pManager.AddNumberParameter("Ang", "Ang", "Radiation angle as a multiple of Pi (0.5 = eighth-space, 2.0 = half-space)", GH_ParamAccess.item, 2.0);
        pManager.AddNumberParameter("Eg", "Eg", "Drive voltage (V); 2.83 V = 1 W / 8 Ω", GH_ParamAccess.item, 2.83);
        pManager.AddNumberParameter("Rg", "Rg", "Generator output resistance (Ω)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("Fta", "Fta", "Tapped-horn throat absorption coefficient (radiation row, rightmost cell)", GH_ParamAccess.item, 6.47);

        // Horn segment areas S1..S5 (11..15)
        pManager.AddNumberParameter("S1", "S1", "Throat area at the driver's rear (cm²)", GH_ParamAccess.item, 668.0);
        pManager.AddNumberParameter("S2", "S2", "Segment 1 mouth / segment 2 throat area (cm²)", GH_ParamAccess.item, 395.0);
        pManager.AddNumberParameter("S3", "S3", "Segment 2 mouth / segment 3 throat area (cm²)", GH_ParamAccess.item, 700.0);
        pManager.AddNumberParameter("S4", "S4", "Segment 3 mouth / segment 4 throat area (cm²)", GH_ParamAccess.item, 1682.86);
        pManager.AddNumberParameter("S5", "S5", "Segment 4 mouth area (cm²)", GH_ParamAccess.item, 2734.50);

        // Horn segment lengths L12..L45 (16..19)
        pManager.AddNumberParameter("L12", "L12", "Segment 1 length (cm)", GH_ParamAccess.item, 21.57);
        pManager.AddNumberParameter("L23", "L23", "Segment 2 length (cm)", GH_ParamAccess.item, 22.0);
        pManager.AddNumberParameter("L34", "L34", "Segment 3 length (cm)", GH_ParamAccess.item, 250.0);
        pManager.AddNumberParameter("L45", "L45", "Segment 4 length (cm)", GH_ParamAccess.item, 50.0);

        // Horn segment flares F12..F45 (20..23) — 0 for parabolic / conical
        pManager.AddNumberParameter("F12", "F12", "Segment 1 flare parameter (0 for parabolic / conical)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F23", "F23", "Segment 2 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F34", "F34", "Segment 3 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F45", "F45", "Segment 4 flare parameter", GH_ParamAccess.item, 0.0);

        // Shape (24) — Par matches the captured th18 record.
        pManager.AddTextParameter("Shape", "Shp",
            "Segment flare shape: Con (conical), Exp (exponential), Par (parabolic), Hyp (hyperbolic)",
            GH_ParamAccess.item, "Par");

        // Template (25) — name of the .dat file in Hornresp's Data folder that already has the
        // TH topology selected. Hornresp's File > Open form only lists files from that folder.
        pManager.AddTextParameter("Template", "Tpl",
            "Hornresp .dat file (no extension) containing a TH-configured record to open before pushing parameters",
            GH_ParamAccess.item, "aatap");

        // Metadata (26..27)
        pManager.AddTextParameter("Comment", "C", "Record comment / name", GH_ParamAccess.item, "BC 18DS115_8O - my model lengths");
        pManager.AddIntegerParameter("Record ID", "ID", "Record identifier", GH_ParamAccess.item, 1);
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Record", "R", "Assembled Tapped-Horn Hornresp record", GH_ParamAccess.item);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        double sd = 0, bl = 0, cms = 0, rms = 0, mmd = 0, le = 0, re = 0;
        double ang = 2.0, eg = 2.83, rg = 0, fta = 6.47;
        var s = new double[5];
        var l = new double[4];
        var f = new double[4];
        string shapeText = "Par";
        string template = "aatap";
        string comment = "Tapped Horn";
        int recordId = 1;

        DA.GetData(0, ref sd); DA.GetData(1, ref bl); DA.GetData(2, ref cms); DA.GetData(3, ref rms);
        DA.GetData(4, ref mmd); DA.GetData(5, ref le); DA.GetData(6, ref re);
        DA.GetData(7, ref ang); DA.GetData(8, ref eg); DA.GetData(9, ref rg); DA.GetData(10, ref fta);
        DA.GetData(11, ref s[0]); DA.GetData(12, ref s[1]); DA.GetData(13, ref s[2]);
        DA.GetData(14, ref s[3]); DA.GetData(15, ref s[4]);
        DA.GetData(16, ref l[0]); DA.GetData(17, ref l[1]); DA.GetData(18, ref l[2]); DA.GetData(19, ref l[3]);
        DA.GetData(20, ref f[0]); DA.GetData(21, ref f[1]); DA.GetData(22, ref f[2]); DA.GetData(23, ref f[3]);
        DA.GetData(24, ref shapeText);
        DA.GetData(25, ref template);
        DA.GetData(26, ref comment); DA.GetData(27, ref recordId);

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

        var record = new HornrespRecord
        {
            RecordId = recordId,
            Comment = string.IsNullOrWhiteSpace(comment) ? "Tapped Horn" : comment,
            SystemType = SystemType.Th,
            TappedHornTemplate = string.IsNullOrWhiteSpace(template) ? "aatap" : template,
            Driver = new DriverParameters
            {
                Sd = sd, Bl = bl, Cms = cms, Rms = rms, Mmd = mmd, Le = le, Re = re,
            },
            Segments = segments,
            // TH has no separate rear / throat chamber — leave at defaults (all zero).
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

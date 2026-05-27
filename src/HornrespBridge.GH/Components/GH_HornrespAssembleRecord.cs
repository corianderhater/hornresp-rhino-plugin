using Grasshopper.Kernel;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Assembles a <see cref="HornrespRecord"/> from numeric inputs. Cheap and pure — it re-solves on
/// every slider change without touching Hornresp. Feed its output into <c>Simulate (Hornresp)</c>.
/// </summary>
public sealed class GH_HornrespAssembleRecord : GH_Component
{
    public GH_HornrespAssembleRecord()
        : base("Assemble Hornresp Record", "HrRecord",
               "Build a Hornresp design record from driver, chamber, horn-segment and amplifier values.",
               "Hornresp", "Model")
    {
    }

    public override Guid ComponentGuid => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a04");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        var dd = DriverParameters.Default();

        // Driver T/S (0..6)
        pManager.AddNumberParameter("Sd", "Sd", "Piston area (cm²)", GH_ParamAccess.item, dd.Sd);
        pManager.AddNumberParameter("Bl", "Bl", "Force factor (T·m)", GH_ParamAccess.item, dd.Bl);
        pManager.AddNumberParameter("Cms", "Cms", "Suspension compliance (m/N)", GH_ParamAccess.item, dd.Cms);
        pManager.AddNumberParameter("Rms", "Rms", "Mechanical resistance (N·s/m)", GH_ParamAccess.item, dd.Rms);
        pManager.AddNumberParameter("Mmd", "Mmd", "Diaphragm mass (g)", GH_ParamAccess.item, dd.Mmd);
        pManager.AddNumberParameter("Le", "Le", "Voice-coil inductance (mH)", GH_ParamAccess.item, dd.Le);
        pManager.AddNumberParameter("Re", "Re", "Voice-coil DC resistance (Ω)", GH_ParamAccess.item, dd.Re);

        // Amplifier / radiation (7..10)
        pManager.AddIntegerParameter("Nd", "Nd", "Number of identical drivers", GH_ParamAccess.item, 1);
        pManager.AddNumberParameter("Ang", "Ang", "Radiation angle as a multiple of Pi (0.5 = eighth-space, 2.0 = half-space)", GH_ParamAccess.item, 0.5);
        pManager.AddNumberParameter("Eg", "Eg", "Drive voltage (V); 2.83 V = 1 W / 8 Ω", GH_ParamAccess.item, 2.83);
        pManager.AddNumberParameter("Rg", "Rg", "Generator output resistance (Ω)", GH_ParamAccess.item, 0.0);

        // Chamber / port (11..16)
        pManager.AddNumberParameter("Vrc", "Vrc", "Rear chamber volume (L)", GH_ParamAccess.item, 14.0);
        pManager.AddNumberParameter("Lrc", "Lrc", "Rear chamber length (cm)", GH_ParamAccess.item, 16.0);
        pManager.AddNumberParameter("Vtc", "Vtc", "Throat chamber volume (cc)", GH_ParamAccess.item, 900.0);
        pManager.AddNumberParameter("Atc", "Atc", "Throat chamber area (cm²)", GH_ParamAccess.item, 350.0);
        pManager.AddNumberParameter("Ap", "Ap", "Port area (cm²)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("Lpt", "Lpt", "Port length (cm)", GH_ParamAccess.item, 0.0);

        // Horn segment areas S1..S5 (17..21)
        pManager.AddNumberParameter("S1", "S1", "Segment 1 throat area (cm²)", GH_ParamAccess.item, 80.0);
        pManager.AddNumberParameter("S2", "S2", "Segment 1 mouth / segment 2 throat area (cm²)", GH_ParamAccess.item, 350.0);
        pManager.AddNumberParameter("S3", "S3", "Segment 2 mouth / segment 3 throat area (cm²)", GH_ParamAccess.item, 2400.0);
        pManager.AddNumberParameter("S4", "S4", "Segment 3 mouth / segment 4 throat area (cm²)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("S5", "S5", "Segment 4 mouth area (cm²)", GH_ParamAccess.item, 0.0);

        // Horn segment lengths L12..L45 (22..25)
        pManager.AddNumberParameter("L12", "L12", "Segment 1 length (cm)", GH_ParamAccess.item, 60.0);
        pManager.AddNumberParameter("L23", "L23", "Segment 2 length (cm)", GH_ParamAccess.item, 75.0);
        pManager.AddNumberParameter("L34", "L34", "Segment 3 length (cm)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("L45", "L45", "Segment 4 length (cm)", GH_ParamAccess.item, 0.0);

        // Horn segment flares F12..F45 (26..29)
        pManager.AddNumberParameter("F12", "F12", "Segment 1 flare parameter (0 for conical)", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F23", "F23", "Segment 2 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F34", "F34", "Segment 3 flare parameter", GH_ParamAccess.item, 0.0);
        pManager.AddNumberParameter("F45", "F45", "Segment 4 flare parameter", GH_ParamAccess.item, 0.0);

        // Metadata (30..31)
        pManager.AddTextParameter("Comment", "C", "Record comment / name", GH_ParamAccess.item, "Untitled");
        pManager.AddIntegerParameter("Record ID", "ID", "Record identifier", GH_ParamAccess.item, 1);
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Record", "R", "Assembled Hornresp record", GH_ParamAccess.item);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        double sd = 0, bl = 0, cms = 0, rms = 0, mmd = 0, le = 0, re = 0;
        double ang = 2.0, eg = 2.83, rg = 0;
        double vrc = 0, lrc = 0, vtc = 0, atc = 0, ap = 0, lpt = 0;
        var s = new double[5];
        var l = new double[4];
        var f = new double[4];
        int nd = 1, recordId = 1;
        string comment = "Untitled";

        DA.GetData(0, ref sd); DA.GetData(1, ref bl); DA.GetData(2, ref cms); DA.GetData(3, ref rms);
        DA.GetData(4, ref mmd); DA.GetData(5, ref le); DA.GetData(6, ref re);
        DA.GetData(7, ref nd); DA.GetData(8, ref ang); DA.GetData(9, ref eg); DA.GetData(10, ref rg);
        DA.GetData(11, ref vrc); DA.GetData(12, ref lrc); DA.GetData(13, ref vtc);
        DA.GetData(14, ref atc); DA.GetData(15, ref ap); DA.GetData(16, ref lpt);
        DA.GetData(17, ref s[0]); DA.GetData(18, ref s[1]); DA.GetData(19, ref s[2]);
        DA.GetData(20, ref s[3]); DA.GetData(21, ref s[4]);
        DA.GetData(22, ref l[0]); DA.GetData(23, ref l[1]); DA.GetData(24, ref l[2]); DA.GetData(25, ref l[3]);
        DA.GetData(26, ref f[0]); DA.GetData(27, ref f[1]); DA.GetData(28, ref f[2]); DA.GetData(29, ref f[3]);
        DA.GetData(30, ref comment); DA.GetData(31, ref recordId);

        // A segment exists when it has a positive length; areas come from the S-ladder.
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
                // v1 emits conical segments (geometrically unambiguous, always imports cleanly).
                // Exponential/parabolic/hyperbolic need a consistent flare value — future enhancement.
                Shape = SegmentShape.Con,
            });
        }

        if (segments.Count == 0)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                "No horn segments: set at least L12 > 0. The record has no horn.");

        var record = new HornrespRecord
        {
            RecordId = recordId,
            Comment = string.IsNullOrWhiteSpace(comment) ? "Untitled" : comment,
            Driver = new DriverParameters
            {
                Sd = sd, Bl = bl, Cms = cms, Rms = rms, Mmd = mmd, Le = le, Re = re,
            },
            Segments = segments,
            Chamber = new ChamberParameters
            {
                Vrc = vrc, Lrc = lrc, Vtc = vtc, Atc = atc, Ap = ap, Lpt = lpt,
            },
            Radiation = new RadiationSettings { AngPiFactor = ang, Eg = eg, Rg = rg, Nd = Math.Max(1, nd) },
        };

        DA.SetData(0, new GH_HornrespRecordGoo(record));
    }
}

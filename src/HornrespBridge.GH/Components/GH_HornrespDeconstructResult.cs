using Grasshopper.Kernel;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>Splits a Hornresp <see cref="ResultSet"/> into parallel frequency / value lists for plotting.</summary>
public sealed class GH_HornrespDeconstructResult : GH_Component
{
    public GH_HornrespDeconstructResult()
        : base("Deconstruct Result", "HrResult",
               "Break a Hornresp simulation result into frequency and value lists (SPL, impedance, " +
               "phase, displacement) for charting.",
               "Hornresp", "Solve")
    {
    }

    public override Guid ComponentGuid => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a05");
    public override GH_Exposure Exposure => GH_Exposure.secondary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddGenericParameter("Result", "R", "Hornresp simulation result", GH_ParamAccess.item);
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddNumberParameter("Frequency", "Hz", "Frequencies (Hz)", GH_ParamAccess.list);
        pManager.AddNumberParameter("SPL", "SPL", "Sound pressure level (dB)", GH_ParamAccess.list);
        pManager.AddNumberParameter("Impedance", "Z", "Electrical impedance magnitude (Ω)", GH_ParamAccess.list);
        pManager.AddNumberParameter("Impedance Phase", "Zφ", "Impedance phase (degrees)", GH_ParamAccess.list);
        pManager.AddNumberParameter("Phase", "φ", "Acoustic phase (degrees)", GH_ParamAccess.list);
        pManager.AddNumberParameter("Displacement", "X", "Diaphragm displacement", GH_ParamAccess.list);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        GH_HornrespResultGoo? goo = null;
        if (!DA.GetData(0, ref goo) || goo?.Value is not { } result)
            return;

        if (result.IsEmpty)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark, "Result set is empty.");
            return;
        }

        var spl = result.Get(ExportType.Spl);
        var imp = result.Get(ExportType.Impedance);
        var phase = result.Get(ExportType.Phase);
        var disp = result.Get(ExportType.Displacement);

        // Frequencies: take from whichever curve is present (they share the same log grid).
        var freqSource = spl ?? imp ?? phase ?? disp;
        DA.SetDataList(0, freqSource!.Frequencies);

        DA.SetDataList(1, spl?.Magnitudes);
        DA.SetDataList(2, imp?.Magnitudes);
        DA.SetDataList(3, imp is { HasPhase: true } ? imp.Phases : null);
        // Prefer phase carried alongside SPL; fall back to a dedicated phase curve.
        DA.SetDataList(4, spl is { HasPhase: true } ? spl.Phases : phase?.Magnitudes);
        DA.SetDataList(5, disp?.Magnitudes);
    }
}

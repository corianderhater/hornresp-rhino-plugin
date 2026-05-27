using Grasshopper.Kernel;
using HornrespBridge.Core.Io;

namespace HornrespBridge.GH.Components;

/// <summary>Reads a Hornresp <c>Drivers\*.txt</c> file and outputs its Thiele/Small parameters.</summary>
public sealed class GH_HornrespDriverFromFile : GH_Component
{
    public GH_HornrespDriverFromFile()
        : base("Driver From File", "HrDriver",
               "Parse a Hornresp driver (.txt) file into its Thiele/Small parameters, ready to feed " +
               "into Assemble Hornresp Record.",
               "Hornresp", "Model")
    {
    }

    public override Guid ComponentGuid => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a03");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddTextParameter("Path", "P", "Full path to a Hornresp driver .txt file", GH_ParamAccess.item);
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddTextParameter("Name", "N", "Driver name", GH_ParamAccess.item);
        pManager.AddNumberParameter("Sd", "Sd", "Piston area (cm²)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Bl", "Bl", "Force factor (T·m)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Cms", "Cms", "Suspension compliance (m/N)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Rms", "Rms", "Mechanical resistance (N·s/m)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Mmd", "Mmd", "Diaphragm mass (g)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Le", "Le", "Voice-coil inductance (mH)", GH_ParamAccess.item);
        pManager.AddNumberParameter("Re", "Re", "Voice-coil DC resistance (Ω)", GH_ParamAccess.item);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        string path = "";
        if (!DA.GetData(0, ref path) || string.IsNullOrWhiteSpace(path)) return;

        if (!System.IO.File.Exists(path))
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Driver file not found: {path}");
            return;
        }

        try
        {
            var d = DriverFileParser.ParseFile(path);
            DA.SetData(0, d.Name ?? "");
            DA.SetData(1, d.Sd);
            DA.SetData(2, d.Bl);
            DA.SetData(3, d.Cms);
            DA.SetData(4, d.Rms);
            DA.SetData(5, d.Mmd);
            DA.SetData(6, d.Le);
            DA.SetData(7, d.Re);
        }
        catch (Exception ex)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Failed to parse driver file: {ex.Message}");
        }
    }
}

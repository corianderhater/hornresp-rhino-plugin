using Grasshopper.Kernel;
using HornrespBridge.Core.Config;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>Builds (and persists) the Hornresp executable + Import/Export folder configuration.</summary>
public sealed class GH_HornrespConfig : GH_Component
{
    public GH_HornrespConfig()
        : base("Hornresp Config", "HrCfg",
               "Locate the Hornresp executable and Import/Export folders. Leave inputs empty to " +
               "auto-detect the install.",
               "Hornresp", "Util")
    {
    }

    public override Guid ComponentGuid => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a02");
    public override GH_Exposure Exposure => GH_Exposure.secondary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddTextParameter("Exe Path", "Exe", "Full path to Hornresp.exe (blank = auto-detect)", GH_ParamAccess.item, "");
        pManager.AddTextParameter("Import Dir", "In", "Folder Hornresp imports records from (blank = default)", GH_ParamAccess.item, "");
        pManager.AddTextParameter("Export Dir", "Out", "Folder simulation results are written to (blank = default)", GH_ParamAccess.item, "");
        pManager.AddIntegerParameter("Timeout", "T", "Per-run timeout, seconds", GH_ParamAccess.item, 90);
        for (int i = 0; i < pManager.ParamCount; i++) pManager[i].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Config", "C", "Hornresp configuration", GH_ParamAccess.item);
        pManager.AddTextParameter("Status", "S", "Whether the configured executable was found", GH_ParamAccess.item);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        string exe = "", importDir = "", exportDir = "";
        int timeoutSec = 90;
        DA.GetData(0, ref exe);
        DA.GetData(1, ref importDir);
        DA.GetData(2, ref exportDir);
        DA.GetData(3, ref timeoutSec);

        var cfg = HornrespConfig.Load().WithOverrides(
            exePath: exe, importDir: importDir, exportDir: exportDir, timeoutMs: Math.Max(1, timeoutSec) * 1000);

        if (cfg.IsValid)
            cfg.Save();
        else
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning,
                $"Hornresp executable not found at '{cfg.ExePath}'. Set the Exe Path input.");

        DA.SetData(0, new GH_HornrespConfigGoo(cfg));
        DA.SetData(1, cfg.IsValid ? $"OK — {cfg.ExePath}" : $"NOT FOUND — {cfg.ExePath}");
    }
}

using Grasshopper.Kernel;
using HornrespBridge.Core;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Runs a full Hornresp simulation for a record: write import file → drive Hornresp (import →
/// calculate → export) → parse results.
///
/// <para>Gated by a <c>Run</c> toggle and cached by an input signature, so it only launches Hornresp
/// when <c>Run</c> is true AND the inputs changed since the last run; otherwise it returns the last
/// result. v1 runs synchronously on the solver thread (the GUI is briefly busy during automation).
/// Upgrading to an async component is a localized change — <see cref="HornrespSession.RunAsync"/>
/// already exists.</para>
/// </summary>
public sealed class GH_HornrespSimulate : GH_Component
{
    private static readonly ExportType[] AllExports =
        { ExportType.Spl, ExportType.Impedance, ExportType.Phase, ExportType.Displacement };

    private readonly HornrespImportSerializer _serializer = new();
    private string? _lastSignature;
    private ResultSet? _lastResult;

    public GH_HornrespSimulate()
        : base("Simulate (Hornresp)", "HrSim",
               "Drive Hornresp to simulate a record and read back the exported result curves. " +
               "Set Run = true to launch; results are cached until inputs change.",
               "Hornresp", "Solve")
    {
    }

    public override Guid ComponentGuid => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a06");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddGenericParameter("Record", "R", "Hornresp record to simulate", GH_ParamAccess.item);
        pManager.AddGenericParameter("Config", "C", "Hornresp configuration (optional; auto-detects if absent)", GH_ParamAccess.item);
        pManager.AddTextParameter("Exports", "E",
            "Result types to export: SPL, Impedance, Phase, Displacement (default: all)", GH_ParamAccess.list);
        pManager.AddBooleanParameter("Run", "Run", "Set true to launch Hornresp and simulate", GH_ParamAccess.item, false);

        pManager[1].Optional = true;
        pManager[2].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Result", "R", "Simulation result curves", GH_ParamAccess.item);
        pManager.AddTextParameter("Log", "L", "Run log / status", GH_ParamAccess.list);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        GH_HornrespRecordGoo? recGoo = null;
        if (!DA.GetData(0, ref recGoo) || recGoo?.Value is not { } record)
            return;

        GH_HornrespConfigGoo? cfgGoo = null;
        DA.GetData(1, ref cfgGoo);
        var cfg = cfgGoo?.Value ?? HornrespConfig.Load();

        var exportNames = new List<string>();
        DA.GetDataList(2, exportNames);
        var exportTypes = ResolveExports(exportNames, out var unknown);
        foreach (var u in unknown)
            AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Unknown export type '{u}' ignored.");

        bool run = false;
        DA.GetData(3, ref run);

        string signature = BuildSignature(record, exportTypes, cfg);

        if (!run)
        {
            EmitCached(DA, "Idle — set Run = true to simulate.");
            return;
        }

        if (!cfg.IsValid)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error,
                $"Hornresp not found at '{cfg.ExePath}'. Wire in a Hornresp Config component to set the path.");
            return;
        }

        if (signature == _lastSignature && _lastResult != null)
        {
            EmitCached(DA, "Up to date — inputs unchanged since last run.");
            return;
        }

        var log = new List<string>();
        try
        {
            var session = new HornrespSession(cfg, _serializer);
            var result = session.Run(record, exportTypes,
                progress: (msg, frac) => log.Add($"[{frac,4:P0}] {msg}"));

            _lastResult = result;
            _lastSignature = signature;
            DA.SetData(0, new GH_HornrespResultGoo(result));
            DA.SetDataList(1, log);
        }
        catch (Exception ex)
        {
            log.Add($"ERROR: {ex.Message}");
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Simulation failed: {ex.Message}");
            DA.SetDataList(1, log);
        }
    }

    private void EmitCached(IGH_DataAccess DA, string status)
    {
        if (_lastResult != null)
            DA.SetData(0, new GH_HornrespResultGoo(_lastResult));
        DA.SetDataList(1, new[]
        {
            _lastResult != null ? status + " (showing cached result)" : status,
        });
    }

    private static List<ExportType> ResolveExports(IReadOnlyList<string> names, out List<string> unknown)
    {
        unknown = new List<string>();
        if (names.Count == 0)
            return AllExports.ToList();

        var result = new List<ExportType>();
        foreach (var n in names)
        {
            if (TryParseExport(n, out var t))
            {
                if (!result.Contains(t)) result.Add(t);
            }
            else if (!string.IsNullOrWhiteSpace(n))
            {
                unknown.Add(n);
            }
        }
        return result.Count == 0 ? AllExports.ToList() : result;
    }

    private static bool TryParseExport(string s, out ExportType type)
    {
        switch (s.Trim().ToLowerInvariant())
        {
            case "spl": type = ExportType.Spl; return true;
            case "impedance" or "z" or "ze": type = ExportType.Impedance; return true;
            case "phase": type = ExportType.Phase; return true;
            case "displacement" or "x": type = ExportType.Displacement; return true;
            default: type = default; return false;
        }
    }

    private string BuildSignature(HornrespRecord record, IReadOnlyList<ExportType> exports, HornrespConfig cfg) =>
        string.Join("|",
            _serializer.ToImportText(record),
            string.Join(",", exports),
            cfg.ExePath, cfg.ImportDir, cfg.ExportDir);
}

using Grasshopper.Kernel;
using HornrespBridge.Core;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Runs a full Hornresp simulation: write import file (OD) or open the TH skeleton .dat (TH) →
/// drive Hornresp → parse results.
///
/// <para>Truly non-blocking: the solver thread kicks off a worker on the thread pool and returns
/// immediately. When the worker completes (or throws), it requests a re-solve via
/// <see cref="GH_Document.ScheduleSolution"/>, and this component picks up the result on that next
/// pass. The Rhino/Grasshopper UI stays responsive even if Hornresp hangs or crashes — the long
/// timeouts in the automation layer no longer freeze the front end.</para>
///
/// <para>Why not <see cref="GH_TaskCapableComponent{T}"/>: that base class blocks the solver until
/// every task completes — fine for parallel CPU work, but defeats UI responsiveness when a single
/// task can wait 90 s for a missing Hornresp window.</para>
/// </summary>
public sealed class GH_HornrespSimulate : GH_Component
{
    /// <summary>Worker output — Results + accumulated progress log + any error.</summary>
    private sealed class SimResult
    {
        public ResultSet? Results;
        public List<string> Log = new();
        public string? Error;
        public string? Signature;
    }

    private static readonly ExportType[] AllExports =
    {
        ExportType.AcousticalImpedance,
        ExportType.Spl,           // Acoustical Power
        ExportType.Impedance,     // Electrical Impedance
        ExportType.Displacement,
        ExportType.Phase,
        ExportType.GroupDelay,
    };

    private readonly HornrespImportSerializer _serializer = new();

    // Last successful result — survives idle solves so the component keeps showing curves.
    private string? _lastSignature;
    private ResultSet? _lastResult;

    // Cross-thread fields — read/write only under _lock.
    private readonly object _lock = new();
    private bool _isRunning;
    private SimResult? _pendingResult;

    public GH_HornrespSimulate()
        : base("Simulate (Hornresp)", "HrSim",
               "Drive Hornresp to simulate a record and read back the result curves. " +
               "Set Run = true to launch. Runs on a background thread — Rhino/GH stay responsive. " +
               "Results are cached until inputs change.",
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
        // ── 1. Pick up a result from a worker that completed since the last solve.
        SimResult? pending;
        bool running;
        lock (_lock)
        {
            pending = _pendingResult;
            _pendingResult = null;
            running = _isRunning;
        }

        if (pending != null)
        {
            if (pending.Error != null)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, $"Simulation failed: {pending.Error}");

            if (pending.Results != null)
            {
                _lastResult = pending.Results;
                _lastSignature = pending.Signature;
            }

            EmitOutputs(DA, pending.Results ?? _lastResult, pending.Log);
            return;
        }

        // ── 2. Solver fires again while a worker is still running — emit cached + status.
        if (running)
        {
            EmitOutputs(DA, _lastResult, new[] { "Simulation running in background…" });
            return;
        }

        // ── 3. No worker active — normal solve: check inputs, decide whether to kick one off.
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
            EmitOutputs(DA, _lastResult, new[]
            {
                _lastResult != null
                    ? "Idle — set Run = true to simulate. (showing cached result)"
                    : "Idle — set Run = true to simulate.",
            });
            return;
        }

        if (!cfg.IsValid)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error,
                $"Hornresp not found at '{cfg.ExePath}'. Wire in a Hornresp Config component to set the path.");
            EmitOutputs(DA, _lastResult, new[] { $"Hornresp not found at '{cfg.ExePath}'." });
            return;
        }

        if (signature == _lastSignature && _lastResult != null)
        {
            EmitOutputs(DA, _lastResult, new[] { "Up to date — inputs unchanged since last run." });
            return;
        }

        // ── 4. Kick off the worker on the thread pool. Capture every input into locals first —
        //      never touch DA or component state from inside Task.Run.
        var doc = OnPingDocument();
        var recordSnapshot = record;
        var cfgSnapshot = cfg;
        var exportsSnapshot = exportTypes;
        var serializerSnapshot = _serializer;

        lock (_lock) { _isRunning = true; }

        Task.Run(() =>
        {
            var log = new List<string>();
            SimResult result;
            try
            {
                var session = new HornrespSession(cfgSnapshot, serializerSnapshot);
                var sets = session.Run(recordSnapshot, exportsSnapshot,
                    progress: (msg, frac) => log.Add($"[{frac,4:P0}] {msg}"));
                result = new SimResult { Results = sets, Log = log, Signature = signature };
            }
            catch (Exception ex)
            {
                log.Add($"ERROR: {ex.Message}");
                result = new SimResult { Error = ex.Message, Log = log };
            }

            lock (_lock)
            {
                _pendingResult = result;
                _isRunning = false;
            }

            // Ask Grasshopper to re-solve us on the UI thread; that's where we'll pick up the
            // result. ScheduleSolution swallows the call if the document is closing, so the
            // worker can't crash on shutdown.
            try
            {
                doc?.ScheduleSolution(5, _ => ExpireSolution(false));
            }
            catch
            {
                // Document or component gone — nothing to report.
            }
        });

        EmitOutputs(DA, _lastResult, new[] { "Starting simulation in background…" });
    }

    private static void EmitOutputs(IGH_DataAccess DA, ResultSet? result, IEnumerable<string> log)
    {
        if (result != null)
            DA.SetData(0, new GH_HornrespResultGoo(result));
        DA.SetDataList(1, log);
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
            case "spl" or "acoustical power" or "power":
                type = ExportType.Spl; return true;
            case "impedance" or "z" or "ze" or "electrical impedance":
                type = ExportType.Impedance; return true;
            case "phase" or "phase response":
                type = ExportType.Phase; return true;
            case "displacement" or "x" or "xd" or "diaphragm displacement":
                type = ExportType.Displacement; return true;
            case "acoustical impedance" or "za":
                type = ExportType.AcousticalImpedance; return true;
            case "group delay" or "delay":
                type = ExportType.GroupDelay; return true;
            default: type = default; return false;
        }
    }

    private string BuildSignature(HornrespRecord record, IReadOnlyList<ExportType> exports, HornrespConfig cfg) =>
        string.Join("|",
            _serializer.ToImportText(record),
            record.SystemType,
            record.TappedHornTemplate,
            string.Join(",", exports),
            cfg.ExePath, cfg.ImportDir, cfg.ExportDir, cfg.TappedHornDatName);
}

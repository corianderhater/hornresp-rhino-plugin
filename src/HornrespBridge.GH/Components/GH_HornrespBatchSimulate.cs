using Grasshopper.Kernel;
using HornrespBridge.Core;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Drives Hornresp through a list of records sequentially in a single Hornresp session — same
/// engine and mutex as <see cref="GH_HornrespSimulate"/>, but built for batch sweeps of dozens or
/// hundreds of designs without one component per design on the canvas.
///
/// <para>Async by default: the work runs on a worker thread and pushes results back as each design
/// completes, so the output list grows live during the run and a wired <c>Preview (Hornresp)</c>
/// updates progressively. A <c>Cancel</c> input lets the user stop the worker between designs.</para>
/// </summary>
public sealed class GH_HornrespBatchSimulate : GH_Component
{
    private static readonly ExportType[] AllExports =
    {
        ExportType.AcousticalImpedance,
        ExportType.Spl,
        ExportType.Impedance,
        ExportType.Displacement,
        ExportType.Phase,
        ExportType.GroupDelay,
    };

    private readonly HornrespImportSerializer _serializer = new();

    // ── Cross-thread state — access only inside `lock (_lock)` from non-worker code. ────────────
    private readonly object _lock = new();
    private bool _isRunning;
    private CancellationTokenSource? _cts;
    private readonly List<ResultSet?> _partial = new();   // grows as the worker completes designs
    private readonly List<string> _log = new();
    private int _currentIndex;
    private int _totalCount;

    // Snapshot of the most-recently completed batch, used for the cache + idle output.
    private List<ResultSet?>? _completedResults;
    private List<string>? _completedLog;
    private string? _completedSignature;

    public GH_HornrespBatchSimulate()
        : base("Batch Simulate (Hornresp)", "HrBatch",
               "Simulate a list of Hornresp records sequentially in one Hornresp session. " +
               "Results appear in the output list as each design finishes; a wired Preview " +
               "updates live. Toggle Cancel to stop between designs.",
               "Hornresp", "Solve")
    {
    }

    public override Guid ComponentGuid => new("a1f8d2c4-6e3b-4a59-bf02-1c8e5d3f4906");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddGenericParameter("Records", "R",
            "List of Hornresp records to simulate in order.", GH_ParamAccess.list);
        pManager.AddGenericParameter("Config", "C",
            "Hornresp configuration (optional; auto-detects if absent).", GH_ParamAccess.item);
        pManager.AddBooleanParameter("Run", "Run",
            "Set true to start (or re-run) the batch.", GH_ParamAccess.item, false);
        pManager.AddBooleanParameter("Cancel", "X",
            "Set true to stop the current batch between designs. The current design finishes; later ones are skipped.",
            GH_ParamAccess.item, false);

        pManager[1].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        pManager.AddGenericParameter("Results", "R",
            "Simulation results, one per input record. Grows as the batch progresses; failed designs are null at their index.",
            GH_ParamAccess.list);
        pManager.AddTextParameter("Log", "L",
            "Per-design status, progress and errors.",
            GH_ParamAccess.list);
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        var goos = new List<GH_HornrespRecordGoo>();
        DA.GetDataList(0, goos);

        GH_HornrespConfigGoo? cfgGoo = null;
        DA.GetData(1, ref cfgGoo);
        var cfg = cfgGoo?.Value ?? HornrespConfig.Load();

        bool run = false;
        DA.GetData(2, ref run);

        bool cancel = false;
        DA.GetData(3, ref cancel);

        // ── 1. Snapshot worker state under the lock so the rest of SolveInstance can be lock-free.
        List<ResultSet?> partial;
        List<string> log;
        bool running;
        int currentIdx;
        int total;
        List<ResultSet?>? completed;
        List<string>? completedLog;
        string? completedSig;
        lock (_lock)
        {
            partial      = new List<ResultSet?>(_partial);
            log          = new List<string>(_log);
            running      = _isRunning;
            currentIdx   = _currentIndex;
            total        = _totalCount;
            completed    = _completedResults;
            completedLog = _completedLog;
            completedSig = _completedSignature;
        }

        // ── 2. Cancel takes priority — only meaningful while running.
        if (cancel && running)
        {
            lock (_lock) { _cts?.Cancel(); }
            EmitOutputs(DA, partial, AppendStatus(log, $"Cancel requested (running {currentIdx + 1} of {total})…"));
            return;
        }

        // ── 3. Worker still in flight — emit progress + partial results so Preview can update.
        if (running)
        {
            EmitOutputs(DA, partial, AppendStatus(log, $"Running {currentIdx + 1} of {total}…"));
            return;
        }

        // ── 4. Not running. Normal solve path.
        var records = new List<HornrespRecord>();
        foreach (var g in goos)
            if (g?.Value is { } r) records.Add(r);

        if (records.Count == 0)
        {
            EmitOutputs(DA, completed ?? new List<ResultSet?>(),
                completedLog ?? new List<string> { "No records wired in." });
            return;
        }

        if (!run)
        {
            EmitOutputs(DA, completed ?? new List<ResultSet?>(),
                completedLog ?? new List<string>
                {
                    completed != null
                        ? $"Idle — {completed.Count} cached results. Set Run = true to re-run."
                        : "Idle — set Run = true to start the batch.",
                });
            return;
        }

        if (!cfg.IsValid)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error,
                $"Hornresp not found at '{cfg.ExePath}'. Wire in a Hornresp Config component to set the path.");
            EmitOutputs(DA, completed ?? new List<ResultSet?>(),
                new List<string> { $"Hornresp not found at '{cfg.ExePath}'." });
            return;
        }

        string signature = BuildSignature(records, cfg);
        if (signature == completedSig && completed != null)
        {
            EmitOutputs(DA, completed,
                AppendStatus(completedLog ?? new List<string>(),
                    $"Up to date — {completed.Count} cached results."));
            return;
        }

        // ── 5. Kick off the worker. Snapshot every input into locals; never touch DA or GH state
        //      from inside Task.Run.
        var cts = new CancellationTokenSource();
        var doc = OnPingDocument();
        var recordsSnapshot = records;
        var cfgSnapshot = cfg;
        var serializerSnapshot = _serializer;

        lock (_lock)
        {
            _isRunning = true;
            _cts = cts;
            _partial.Clear();
            _log.Clear();
            _currentIndex = 0;
            _totalCount = recordsSnapshot.Count;
        }

        Task.Run(() => RunBatch(recordsSnapshot, cfgSnapshot, serializerSnapshot, cts.Token, signature, doc));

        EmitOutputs(DA, new List<ResultSet?>(),
            new List<string> { $"Starting batch — {recordsSnapshot.Count} designs queued…" });
    }

    /// <summary>
    /// Loop body — runs on a thread-pool worker. Calls <see cref="HornrespSession.Run"/> per record,
    /// catches cancellation cleanly, and pings the document to re-solve after every design so the
    /// canvas reflects the growing results list while the batch is still in flight.
    /// </summary>
    private void RunBatch(
        IReadOnlyList<HornrespRecord> records,
        HornrespConfig cfg,
        HornrespImportSerializer serializer,
        CancellationToken token,
        string signature,
        GH_Document? doc)
    {
        var session = new HornrespSession(cfg, serializer);
        bool cancelled = false;

        for (int i = 0; i < records.Count; i++)
        {
            if (token.IsCancellationRequested) { cancelled = true; break; }

            lock (_lock) { _currentIndex = i; }

            ResultSet? result = null;
            string statusMessage;
            try
            {
                int idx = i;
                int total = records.Count;
                result = session.Run(records[i], AllExports,
                    progress: (msg, frac) =>
                    {
                        lock (_lock) { _log.Add($"[{idx + 1}/{total}] [{frac,4:P0}] {msg}"); }
                    },
                    cancellationToken: token);

                statusMessage = $"[{i + 1}/{records.Count}] ✓ '{records[i].Comment}' completed.";
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                break;
            }
            catch (Exception ex)
            {
                statusMessage = $"[{i + 1}/{records.Count}] ✗ '{records[i].Comment}' failed: {ex.Message}";
            }

            lock (_lock)
            {
                _partial.Add(result);
                _log.Add(statusMessage);
            }

            RequestRedraw(doc);
        }

        lock (_lock)
        {
            _completedResults   = new List<ResultSet?>(_partial);
            _completedLog       = new List<string>(_log);
            _completedSignature = cancelled ? null : signature;   // don't cache a partial / cancelled run
            _log.Add(cancelled
                ? $"Batch cancelled at design {_currentIndex + 1} of {_totalCount}."
                : $"Batch complete — {_partial.Count} results.");
            _isRunning = false;
            _cts = null;
        }

        RequestRedraw(doc);
    }

    private void RequestRedraw(GH_Document? doc)
    {
        // ScheduleSolution is callable from any thread; the callback runs on the UI thread.
        // Swallow shutdown-time exceptions so a closing document never crashes the worker.
        try { doc?.ScheduleSolution(5, _ => ExpireSolution(false)); }
        catch { }
    }

    public override void RemovedFromDocument(GH_Document document)
    {
        lock (_lock) { _cts?.Cancel(); }
        base.RemovedFromDocument(document);
    }

    private static void EmitOutputs(IGH_DataAccess DA, List<ResultSet?> results, List<string> log)
    {
        var goos = results.Select(r => r != null ? new GH_HornrespResultGoo(r) : null).ToList();
        DA.SetDataList(0, goos);
        DA.SetDataList(1, log);
    }

    private static List<string> AppendStatus(List<string> log, string msg)
    {
        var l = new List<string>(log) { msg };
        return l;
    }

    private string BuildSignature(IReadOnlyList<HornrespRecord> records, HornrespConfig cfg)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var r in records)
        {
            sb.Append(_serializer.ToImportText(r));
            sb.Append('|');
            sb.Append(r.SystemType);
            sb.Append('|');
            sb.Append(r.TappedHornTemplate);
            sb.Append("¶");
        }
        sb.Append(cfg.ExePath);     sb.Append('|');
        sb.Append(cfg.ImportDir);   sb.Append('|');
        sb.Append(cfg.ExportDir);   sb.Append('|');
        sb.Append(cfg.TappedHornDatName);
        return sb.ToString();
    }
}

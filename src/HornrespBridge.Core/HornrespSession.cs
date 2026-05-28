using System.Diagnostics;
using HornrespBridge.Core.Automation;
using HornrespBridge.Core.Config;
using HornrespBridge.Core.Io;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core;

/// <summary>
/// Orchestrates one end-to-end run: serialize a record → drive Hornresp (import → calculate →
/// export) → parse the exported files into a <see cref="ResultSet"/>. Pure of any Rhino dependency
/// so it can be exercised from the console automation spike.
/// </summary>
public sealed class HornrespSession
{
    /// <summary>Serialises access so two Grasshopper components can't drive one Hornresp at once.</summary>
    private const string GlobalMutexName = @"Global\HornrespBridge.Session";

    private readonly HornrespConfig _config;
    private readonly IRecordSerializer _serializer;
    private readonly Func<HornrespConfig, IHornrespDriver> _driverFactory;

    public HornrespSession(
        HornrespConfig config,
        IRecordSerializer? serializer = null,
        Func<HornrespConfig, IHornrespDriver>? driverFactory = null)
    {
        _config = config;
        _serializer = serializer ?? new HornrespImportSerializer();
        _driverFactory = driverFactory ?? (cfg => new HornrespAutomationDriver(cfg));
    }

    public Task<ResultSet> RunAsync(
        HornrespRecord record,
        IReadOnlyList<ExportType> exportTypes,
        Action<string, double>? progress = null,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(record, exportTypes, progress, cancellationToken), cancellationToken);

    public ResultSet Run(
        HornrespRecord record,
        IReadOnlyList<ExportType> exportTypes,
        Action<string, double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        progress ??= static (_, _) => { };

        using var mutex = new Mutex(false, GlobalMutexName);
        bool held = false;
        try
        {
            held = mutex.WaitOne(TimeSpan.FromMilliseconds(_config.TimeoutMs));
            if (!held)
                throw new InvalidOperationException("Another Hornresp simulation is already in progress.");

            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(_config.ImportDir);
            Directory.CreateDirectory(_config.ExportDir);

            // Alphanumeric names only — Hornresp's export form rejects some characters.
            string guid8 = Guid.NewGuid().ToString("N")[..8];

            using var driver = _driverFactory(_config);

            progress("Launching Hornresp", 0.15);
            driver.LaunchOrAttach();
            cancellationToken.ThrowIfCancellationRequested();

            // OD path: text-import (encodes the whole record in one go).
            // TH path: load a skeleton .dat that already has TH selected, navigate to the TH
            // record, then push parameters into the on-form textboxes. Hornresp's text Import
            // format does not encode the system-type selector, and the UI cycle that does
            // (double-clicking the painted "Nd" label) can't be driven reliably by message-posting.
            if (record.SystemType == SystemType.Od)
            {
                progress("Writing record", 0.20);
                string importPath = Path.Combine(
                    _config.ImportDir, $"hrbridge{record.RecordId}{_serializer.FileExtension}");
                _serializer.WriteFile(record, importPath);

                progress("Importing record", 0.30);
                driver.ImportRecord(importPath);
            }
            else
            {
                // Prefer the per-record template (set on the canvas); fall back to the config default.
                string template = string.IsNullOrWhiteSpace(record.TappedHornTemplate)
                    ? _config.TappedHornDatName
                    : record.TappedHornTemplate;

                // First simulation in this Hornresp session: load the skeleton and navigate to the
                // TH record. Subsequent runs reuse whatever records are already in memory — they
                // just click Add to make a fresh one. The title-bar check is the cheap "are we
                // already set up?" probe.
                if (!driver.IsTemplateLoaded(template))
                {
                    progress($"Opening Tapped-Horn skeleton ({template}.dat)", 0.22);
                    driver.OpenDataFile(template);
                    cancellationToken.ThrowIfCancellationRequested();

                    progress("Navigating to TH record", 0.28);
                    driver.NavigateNext(1);
                    cancellationToken.ThrowIfCancellationRequested();
                }

                progress("Adding a fresh record", 0.32);
                driver.ClickAdd();
                cancellationToken.ThrowIfCancellationRequested();

                progress("Pushing parameters", 0.36);
                driver.PushParameters(record);
            }
            cancellationToken.ThrowIfCancellationRequested();

            progress("Calculating", 0.45);
            driver.Calculate();
            cancellationToken.ThrowIfCancellationRequested();

            // One "All Chart Data" export contains every curve.
            progress("Exporting chart data", 0.65);
            string outPath = Path.Combine(_config.ExportDir, $"hrbridge{guid8}.txt");
            driver.ExportAllChartData(outPath);
            WaitForFileReady(outPath, _config.TimeoutMs, cancellationToken);

            progress("Parsing results", 0.90);
            var all = ChartDataParser.ParseFile(outPath);

            // Honour the requested subset, if any; otherwise return every parsed curve.
            ResultSet results;
            if (exportTypes.Count == 0)
            {
                results = all;
            }
            else
            {
                results = new ResultSet();
                foreach (var type in exportTypes)
                    if (all.Get(type) is { } curve)
                        results.Add(curve);
            }

            // Carry the record's Comment through so preview windows can default the series legend
            // to it instead of "Series 0".
            results.Name = record.Comment ?? "";

            progress("Done", 1.0);
            return results;
        }
        finally
        {
            if (held) mutex.ReleaseMutex();
        }
    }

    /// <summary>Wait until the export file exists, its size has stabilised, and it opens for reading.</summary>
    private static void WaitForFileReady(string path, int timeoutMs, CancellationToken cancellationToken)
    {
        var sw = Stopwatch.StartNew();
        long lastSize = -1;
        int stableTicks = 0;

        while (sw.ElapsedMilliseconds < timeoutMs)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(path))
            {
                long size = SafeLength(path);
                if (size > 0 && size == lastSize)
                {
                    if (++stableTicks >= 2 && CanOpenShared(path)) return;
                }
                else
                {
                    stableTicks = 0;
                }
                lastSize = size;
            }

            Thread.Sleep(150);
        }

        throw new TimeoutException($"Export file was not ready within {timeoutMs} ms: {path}");
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch { return -1; }
    }

    private static bool CanOpenShared(string path)
    {
        try
        {
            using var _ = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

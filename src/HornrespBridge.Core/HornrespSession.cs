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

            progress("Writing record", 0.05);
            string importPath = Path.Combine(
                _config.ImportDir, $"hrbridge{record.RecordId}{_serializer.FileExtension}");
            _serializer.WriteFile(record, importPath);

            using var driver = _driverFactory(_config);

            progress("Launching Hornresp", 0.15);
            driver.LaunchOrAttach();
            cancellationToken.ThrowIfCancellationRequested();

            progress("Importing record", 0.30);
            driver.ImportRecord(importPath);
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

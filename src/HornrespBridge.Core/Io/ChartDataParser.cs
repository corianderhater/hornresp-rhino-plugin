using System.Globalization;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Io;

/// <summary>
/// Parses a Hornresp "All Chart Data" export (chart window → File &gt; Export &gt; All Chart Data).
/// One file contains every result curve as a named column, so a single export yields the whole
/// <see cref="ResultSet"/>.
///
/// <para>Layout (captured — see <c>samples/export/all_chart_data.txt</c> / <c>.csv</c>): a header row,
/// a blank line, then numeric rows. TXT is tab-delimited, CSV is comma-delimited; the decimal point is
/// always '.'. Column names contain spaces/parentheses, so the row is split on the delimiter only.</para>
/// </summary>
public static class ChartDataParser
{
    // ExportType → (magnitude column header, optional phase column header). Order doesn't matter —
    // each entry is matched against the file's actual columns by header text.
    private static readonly (ExportType Type, string Magnitude, string? Phase)[] ColumnMap =
    {
        (ExportType.Spl,                 "SPL (dB)",     "CPhase (deg)"),
        (ExportType.Impedance,           "Ze (ohms)",    "ZePhase (deg)"),
        (ExportType.Phase,               "CPhase (deg)", null),
        (ExportType.Displacement,        "Xd (mm)",      null),
        (ExportType.AcousticalImpedance, "Za (norm)",    null),
        (ExportType.GroupDelay,          "Delay (msec)", null),
    };

    public static ResultSet ParseFile(string path) => Parse(File.ReadAllLines(path));

    public static ResultSet Parse(IReadOnlyList<string> lines)
    {
        var result = new ResultSet();

        int headerIdx = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]) &&
                lines[i].Contains("Freq", StringComparison.OrdinalIgnoreCase))
            {
                headerIdx = i;
                break;
            }
        }
        if (headerIdx < 0) return result;

        char delim = lines[headerIdx].Contains('\t') ? '\t' : ',';
        var headers = lines[headerIdx].Split(delim).Select(h => h.Trim()).ToArray();

        int freqCol = Array.FindIndex(headers, h => h.StartsWith("Freq", StringComparison.OrdinalIgnoreCase));
        if (freqCol < 0) return result;

        int Col(string name) => Array.FindIndex(headers, h => h.Equals(name, StringComparison.OrdinalIgnoreCase));

        var rows = new List<double[]>();
        for (int i = headerIdx + 1; i < lines.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            var cells = lines[i].Split(delim);
            if (cells.Length <= freqCol) continue;

            var values = new double[cells.Length];
            bool ok = true;
            for (int c = 0; c < cells.Length; c++)
            {
                if (!double.TryParse(cells[c].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[c]))
                {
                    ok = false;
                    break;
                }
            }
            if (ok) rows.Add(values);
        }
        if (rows.Count == 0) return result;

        foreach (var (type, magName, phaseName) in ColumnMap)
        {
            int magCol = Col(magName);
            if (magCol < 0) continue;
            int phaseCol = phaseName != null ? Col(phaseName) : -1;

            var points = new List<DataPoint>(rows.Count);
            foreach (var r in rows)
            {
                if (magCol >= r.Length) continue;
                double? phase = phaseCol >= 0 && phaseCol < r.Length ? r[phaseCol] : null;
                points.Add(new DataPoint(r[freqCol], r[magCol], phase));
            }
            if (points.Count > 0)
                result.Add(new ResultCurve(type, points));
        }

        return result;
    }
}

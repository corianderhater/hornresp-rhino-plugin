using System.Globalization;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Io;

/// <summary>
/// Parses a Hornresp exported result file into a <see cref="ResultCurve"/>.
/// <para>
/// Hornresp exports tab- (sometimes space-) delimited text, log-spaced ~10 Hz–20 kHz, with 2 or 3
/// numeric columns: <c>frequency  magnitude  [phase]</c>. Optional header/comment lines (non-numeric,
/// or starting with '*') are skipped. Parsing is culture-invariant and tolerates <c>E</c> notation.
/// The exact header/column behaviour per export type is confirmed in M1a against captured samples.
/// </para>
/// </summary>
public static class ExportResultParser
{
    public static ResultCurve ParseFile(string path, ExportType type) =>
        Parse(File.ReadAllLines(path), type);

    public static ResultCurve Parse(IEnumerable<string> lines, ExportType type)
    {
        var points = new List<DataPoint>();

        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            string trimmed = line.TrimStart();
            if (trimmed.StartsWith('*') || trimmed.StartsWith('#')) continue;

            var tokens = trimmed.Split(
                new[] { '\t', ' ', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length < 2) continue;

            if (!TryParse(tokens[0], out double freq) || !TryParse(tokens[1], out double mag))
                continue; // header row or stray text

            double? phase = null;
            if (tokens.Length >= 3 && TryParse(tokens[2], out double ph))
                phase = ph;

            points.Add(new DataPoint(freq, mag, phase));
        }

        return new ResultCurve(type, points);
    }

    private static bool TryParse(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}

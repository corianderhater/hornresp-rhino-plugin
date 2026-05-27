using System.Globalization;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Io;

/// <summary>
/// Parses a Hornresp <c>Drivers\*.txt</c> file into <see cref="DriverParameters"/>.
/// <para>
/// Format (confirmed against a real install): line 1 is the driver name, then a fixed ORDERED list
/// of <c>Key=Value</c> (or <c>Key = Value</c>) lines. Keys are NOT unique — <c>Le</c>, <c>Rms</c>
/// appear twice (the second occurrence belongs to the advanced lossy-inductance block and is 0 when
/// disabled). We therefore read entries in order and take the FIRST occurrence for the core T/S
/// fields, and look up the uniquely-named advanced fields directly.
/// </para>
/// </summary>
public static class DriverFileParser
{
    public static DriverParameters ParseFile(string path) =>
        Parse(File.ReadAllLines(path));

    public static DriverParameters Parse(IEnumerable<string> lines)
    {
        var raw = lines.ToList();

        string? name = raw
            .FirstOrDefault(l => !string.IsNullOrWhiteSpace(l))
            ?.Trim();
        if (name is not null && name.Contains('='))
            name = null; // first non-blank line was already a key=value, so there is no name line

        // Ordered (key, value) pairs.
        var entries = new List<(string Key, double Value)>();
        foreach (var line in raw)
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;

            string key = line[..eq].Trim();
            string valText = line[(eq + 1)..].Trim();
            if (TryParseNumber(valText, out double value))
                entries.Add((key, value));
        }

        double First(string key) =>
            entries.FirstOrDefault(e => e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;

        double Nth(string key, int occurrence)
        {
            int seen = 0;
            foreach (var e in entries)
            {
                if (!e.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
                if (++seen == occurrence) return e.Value;
            }
            return 0;
        }

        return new DriverParameters
        {
            Name = name,
            Sd = First("Sd"),
            Bl = First("Bl"),
            Cms = First("Cms"),
            Rms = First("Rms"),
            Mmd = First("Mmd"),
            Le = First("Le"),
            Re = First("Re"),
            RePrime = First("Re'"),
            Leb = First("Leb"),
            Le2 = Nth("Le", 2),
            Ke = First("Ke"),
            Rss = First("Rss"),
            LossyLe = First("LossyLe") != 0,
        };
    }

    private static bool TryParseNumber(string text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}

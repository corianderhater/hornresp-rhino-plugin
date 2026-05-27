using System.Globalization;
using System.Text;
using HornrespBridge.Core.Model;

namespace HornrespBridge.Core.Io;

/// <summary>
/// SINGLE source of truth for the Hornresp File &gt; Import / Export record text format.
///
/// <para>The format was captured verbatim from Hornresp v60.10 (see <c>samples/import/default_record.txt</c>
/// and <c>docs/record-format.md</c>): <c>Key = Value</c> lines, <c>|</c>-prefixed section headers, blank
/// lines between groups. Two non-obvious rules:</para>
/// <list type="bullet">
/// <item>Each horn segment's length line uses the FLARE-SHAPE token as its key (e.g. <c>Con = 60.00</c>,
/// <c>Exp = 75.00</c>); an unused segment slot uses the plain <c>L34</c>/<c>L45</c> key instead.</item>
/// <item>The radiation angle is written as a multiple of Pi: <c>Ang = 0.5 x Pi</c>.</item>
/// </list>
/// Fields this bridge does not model (filters, EQ, status flags, max-SPL, filling) are emitted with
/// Hornresp's own defaults so the produced file is a complete, valid record.
/// </summary>
public sealed class HornrespImportSerializer : IRecordSerializer
{
    public string FileExtension => ".txt";

    /// <summary>The "ID" stamp Hornresp v60.10 writes into exported records (a format/version marker).</summary>
    private const string FormatId = "55.30";

    public string ToImportText(HornrespRecord r)
    {
        var sb = new StringBuilder();

        void Line(string s = "") => sb.Append(s).Append("\r\n");
        void KV(string key, string value) => Line($"{key} = {value}");

        // "ID" is a record/format stamp, not a user counter — Hornresp's solver crashes on some values
        // (e.g. "1.00"). Use the value Hornresp itself writes (captured from v60.10); RecordId is not
        // emitted here.
        Line($"ID = {FormatId}");
        Line();
        KV("Comment", r.Comment);
        Line();

        Line("|RADIATION, SOURCE AND MOUTH PARAMETER VALUES:");
        Line();
        KV("Ang", $"{r.Radiation.AngPiFactor.ToString("0.0", CultureInfo.InvariantCulture)} x Pi");
        KV("Eg", Fmt(r.Radiation.Eg));
        KV("Rg", Fmt(r.Radiation.Rg));
        KV("Cir", "1.00");
        Line();

        Line("|HORN PARAMETER VALUES:");
        Line();
        AppendHornSegments(r, KV);
        Line();

        Line("|TRADITIONAL DRIVER PARAMETER VALUES:");
        Line();
        KV("Sd", Fmt(r.Driver.Sd));
        KV("Bl", Fmt(r.Driver.Bl));
        KV("Cms", Fmt(r.Driver.Cms));
        KV("Rms", Fmt(r.Driver.Rms));
        KV("Mmd", Fmt(r.Driver.Mmd));
        KV("Le", Fmt(r.Driver.Le));
        KV("Re", Fmt(r.Driver.Re));
        KV("Nd", r.Radiation.Nd.ToString(CultureInfo.InvariantCulture));
        Line();

        Line("|ADVANCED DRIVER PARAMETER VALUES FOR SEMI-INDUCTANCE MODEL:");
        Line();
        KV("Re'", Fmt(r.Driver.RePrime));
        KV("Leb", Fmt(r.Driver.Leb));
        KV("Le", Fmt(r.Driver.Le2));
        KV("Ke", Fmt(r.Driver.Ke));
        KV("Rss", Fmt(r.Driver.Rss));
        Line();

        Line("|ADVANCED DRIVER PARAMETER VALUES FOR FREQUENCY-DEPENDENT DAMPING MODEL:");
        Line();
        KV("Rms", "0.00");
        KV("Ams", "0.00");
        Line();

        Line("|PASSIVE RADIATOR PARAMETER VALUE:");
        Line();
        KV("Added Mass", "0.00");
        Line();

        Line("|CHAMBER PARAMETER VALUES:");
        Line();
        KV("Vrc", Fmt(r.Chamber.Vrc));
        KV("Lrc", Fmt(r.Chamber.Lrc));
        KV("Fr", "40000.00");           // absorbent filling airflow resistance (not modelled → "no fill")
        KV("Tal", "4.00");              // filling thickness (not modelled)
        KV("Vtc", Fmt(r.Chamber.Vtc));
        KV("Atc", Fmt(r.Chamber.Atc));
        Line();
        KV("Acoustic Path Length", "0.0");
        Line();

        sb.Append(DefaultTail);
        return sb.ToString();
    }

    public void WriteFile(HornrespRecord record, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, ToImportText(record), new UTF8Encoding(false));
    }

    private static void AppendHornSegments(HornrespRecord r, Action<string, string> kv)
    {
        // Each segment block lists its own throat/mouth area independently. Used segments chain
        // (block i throat = block i-1 mouth); UNUSED slots reset to 0 — matching Hornresp's own
        // export (e.g. "S3 = 2400.00" for the last used segment, then "S3 = 0.00" for the next).
        int count = r.Segments.Count;
        for (int i = 0; i < 4; i++)
        {
            int a = i + 1, b = i + 2;
            bool active = i < count;

            double throat = active ? (i == 0 ? r.Segments[0].StartArea : r.Segments[i - 1].EndArea) : 0;
            double mouth = active ? r.Segments[i].EndArea : 0;
            kv($"S{a}", Fmt(throat));
            kv($"S{b}", Fmt(mouth));

            // The length line's key is the flare-shape token for a used segment, else the plain "L".
            string lengthKey = active ? r.Segments[i].Shape.ToString() : $"L{a}{b}";
            kv(lengthKey, Fmt(active ? r.Segments[i].Length : 0));
            kv($"F{a}{b}", Fmt(active ? r.Segments[i].Flare : 0));
        }
    }

    /// <summary>Hornresp-style number: 2 dp, or E-notation for very small / very large magnitudes.</summary>
    private static string Fmt(double v)
    {
        if (v == 0) return "0.00";
        double a = Math.Abs(v);
        if (a < 0.01 || a >= 1e6)
            return v.ToString("0.00E+00", CultureInfo.InvariantCulture);
        return v.ToString("0.00", CultureInfo.InvariantCulture);
    }

    // Sections this bridge doesn't model, emitted at Hornresp's captured defaults so the record is
    // complete and importable. Verbatim from samples/import/default_record.txt (v60.10).
    private const string DefaultTail =
        "|MAXIMUM SPL PARAMETER VALUES:\r\n\r\n" +
        "Pamp = 100\r\nVamp = 25\r\nIamp = 4\r\nPmax = 100\r\nXmax = 5.0\r\n\r\n" +
        "Maximum SPL Setting = 3\r\n\r\n" +
        "|ABSORBENT FILLING MATERIAL PARAMETER VALUES:\r\n\r\n" +
        "Fr1 = 0.00\r\nFr2 = 0.00\r\nFr3 = 0.00\r\nFr4 = 0.00\r\n\r\n" +
        "Tal1 = 100\r\nTal2 = 100\r\nTal3 = 100\r\nTal4 = 100\r\n\r\n" +
        "|ACTIVE BAND PASS FILTER PARAMETER VALUES:\r\n\r\n" +
        "High Pass Frequency = 0\r\nHigh Pass Slope = 1\r\nLow Pass Frequency = 0\r\nLow Pass Slope = 1\r\n\r\n" +
        "Butterworth High Pass Order = 1\r\nButterworth Low Pass Order = 1\r\n" +
        "Linkwitz-Riley High Pass Order = 2\r\nLinkwitz-Riley Low Pass Order = 2\r\n" +
        "Bessel High Pass Order = 1\r\nBessel Low Pass Order = 1\r\n\r\n" +
        "2nd Order High Pass Q = 0.5\r\n2nd Order Low Pass Q = 0.5\r\n" +
        "4th Order High Pass Q = 0.5\r\n4th Order Low Pass Q = 0.5\r\n\r\n" +
        "Active Filter Alignment = 1\r\nActive Filter On / Off Switch = 1\r\n\r\n" +
        "|PASSIVE FILTER PARAMETER VALUES:\r\n\r\n" +
        "Series / Parallel 1 = S\r\nSeries / Parallel 2 = S\r\nSeries / Parallel 3 = S\r\nSeries / Parallel 4 = S\r\n\r\n" +
        "|EQUALISER FILTER PARAMETER VALUES:\r\n\r\n" +
        "Band 1 Frequency = 0\r\nBand 1 Q Factor = 0.01\r\nBand 1 Gain = 0.0\r\nBand 1 Type = -1\r\n" +
        "Band 2 Frequency = 0\r\nBand 2 Q Factor = 0.01\r\nBand 2 Gain = 0.0\r\nBand 2 Type = -1\r\n" +
        "Band 3 Frequency = 0\r\nBand 3 Q Factor = 0.01\r\nBand 3 Gain = 0.0\r\nBand 3 Type = -1\r\n" +
        "Band 4 Frequency = 0\r\nBand 4 Q Factor = 0.01\r\nBand 4 Gain = 0.0\r\nBand 4 Type = -1\r\n" +
        "Band 5 Frequency = 0\r\nBand 5 Q Factor = 0.01\r\nBand 5 Gain = 0.0\r\nBand 5 Type = -1\r\n" +
        "Band 6 Frequency = 0\r\nBand 6 Q Factor = 0.01\r\nBand 6 Gain = 0.0\r\nBand 6 Type = -1\r\n\r\n" +
        "|STATUS FLAGS:\r\n\r\n" +
        "Auto Path Flag = 0\r\nLossy Inductance Model Flag = 0\r\nSemi-Inductance Model Flag = 0\r\n" +
        "Damping Model Flag = 0\r\nClosed Mouth Flag = 0\r\nContinuous Flag = 1\r\nEnd Correction Flag = 1\r\n\r\n" +
        "|OTHER SETTINGS:\r\n\r\n" +
        "Filter Type Index = 0\r\nFilter Input Index = 0\r\nFilter Output Index = 0\r\n\r\n" +
        "Filter Type = 1\r\n\r\n" +
        "MEH Configuration = 0\r\nME Amplifier Polarity Value = 1\r\n";
}

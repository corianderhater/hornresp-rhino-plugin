namespace HornrespBridge.Core.Model;

/// <summary>One frequency-domain sample: magnitude (and optional phase) at a frequency.</summary>
public readonly struct DataPoint
{
    public DataPoint(double frequency, double magnitude, double? phase = null)
    {
        Frequency = frequency;
        Magnitude = magnitude;
        Phase = phase;
    }

    /// <summary>Frequency, Hz.</summary>
    public double Frequency { get; }

    /// <summary>Magnitude — dB for SPL, ohms for impedance, etc.</summary>
    public double Magnitude { get; }

    /// <summary>Phase, degrees, if present in the export.</summary>
    public double? Phase { get; }
}

/// <summary>A single parsed export curve (e.g. SPL response).</summary>
public sealed class ResultCurve
{
    public ResultCurve(ExportType type, IReadOnlyList<DataPoint> points)
    {
        Type = type;
        Points = points;
    }

    public ExportType Type { get; }

    public IReadOnlyList<DataPoint> Points { get; }

    public bool HasPhase => Points.Count > 0 && Points[0].Phase.HasValue;

    public IEnumerable<double> Frequencies => Points.Select(p => p.Frequency);
    public IEnumerable<double> Magnitudes => Points.Select(p => p.Magnitude);
    public IEnumerable<double> Phases => Points.Select(p => p.Phase ?? double.NaN);
}

/// <summary>The complete set of curves produced by one simulation run, keyed by export type.</summary>
public sealed class ResultSet
{
    private readonly Dictionary<ExportType, ResultCurve> _curves = new();

    /// <summary>
    /// Human-readable label for this result, used as the default series name in preview windows.
    /// Populated from <see cref="HornrespRecord.Comment"/> at the end of the simulation session;
    /// empty for results created outside that pipeline.
    /// </summary>
    public string Name { get; set; } = "";

    public IReadOnlyDictionary<ExportType, ResultCurve> Curves => _curves;

    public void Add(ResultCurve curve) => _curves[curve.Type] = curve;

    public ResultCurve? Get(ExportType type) =>
        _curves.TryGetValue(type, out var c) ? c : null;

    public bool IsEmpty => _curves.Count == 0;
}

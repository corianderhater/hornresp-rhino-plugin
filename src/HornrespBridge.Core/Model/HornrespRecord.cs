namespace HornrespBridge.Core.Model;

/// <summary>
/// An immutable, format-agnostic Hornresp loudspeaker design. Holds no knowledge of any on-disk
/// layout — serialization lives in <see cref="Io.HornrespImportSerializer"/> /
/// <see cref="Io.HornrespDatSerializer"/>.
/// </summary>
public sealed class HornrespRecord
{
    public int RecordId { get; init; } = 1;

    public string Comment { get; init; } = "Untitled";

    /// <summary>
    /// Loudspeaker topology. The text Import file always loads as <see cref="Model.SystemType.Od"/>;
    /// non-OD records are reached by opening a skeleton .dat (see <see cref="TappedHornTemplate"/>).
    /// </summary>
    public SystemType SystemType { get; init; } = SystemType.Od;

    /// <summary>
    /// File name (no extension, no path) of the Hornresp .dat database to open on the Tapped-Horn
    /// path. The file must live in Hornresp's own Data folder (the only place its File &gt; Open
    /// form lists files from). Ignored when <see cref="SystemType"/> is OD.
    /// </summary>
    public string TappedHornTemplate { get; init; } = "";

    public DriverParameters Driver { get; init; } = DriverParameters.Default();

    /// <summary>Horn segments, throat-to-mouth (up to four).</summary>
    public IReadOnlyList<HornSegment> Segments { get; init; } = Array.Empty<HornSegment>();

    public ChamberParameters Chamber { get; init; } = ChamberParameters.None();

    public RadiationSettings Radiation { get; init; } = RadiationSettings.Default();

    /// <summary>
    /// A minimal valid design seeded from Hornresp's built-in defaults: the Default Driver plus a
    /// single 100 cm² → 1000 cm², 100 cm exponential horn segment in half-space.
    /// </summary>
    /// <summary>
    /// Hornresp's built-in default design (captured from <c>default_record.txt</c>): a two-segment
    /// Con+Exp horn with a rear + throat chamber, in eighth-space. This is a known-good, fully
    /// *calculable* record — a minimal no-chamber horn can crash Hornresp's solver.
    /// </summary>
    public static HornrespRecord Default() => new()
    {
        RecordId = 1,
        Comment = "Untitled",
        Driver = DriverParameters.Default(),
        Segments = new[]
        {
            new HornSegment { StartArea = 80.0, EndArea = 350.0, Length = 60.0, Flare = 0.0, Shape = SegmentShape.Con },
            new HornSegment { StartArea = 350.0, EndArea = 2400.0, Length = 75.0, Flare = 70.27, Shape = SegmentShape.Exp },
        },
        Chamber = new ChamberParameters { Vrc = 14.0, Lrc = 16.0, Vtc = 900.0, Atc = 350.0 },
        Radiation = new RadiationSettings { AngPiFactor = 0.5, Eg = 2.83, Rg = 0.0, Nd = 1 },
    };

    public HornrespRecord With(Action<Builder> mutate)
    {
        var b = new Builder(this);
        mutate(b);
        return b.Build();
    }

    /// <summary>Mutable builder for ergonomic construction from components (e.g. Grasshopper).</summary>
    public sealed class Builder
    {
        public int RecordId;
        public string Comment;
        public SystemType SystemType;
        public string TappedHornTemplate;
        public DriverParameters Driver;
        public List<HornSegment> Segments;
        public ChamberParameters Chamber;
        public RadiationSettings Radiation;

        public Builder(HornrespRecord? from = null)
        {
            from ??= Default();
            RecordId = from.RecordId;
            Comment = from.Comment;
            SystemType = from.SystemType;
            TappedHornTemplate = from.TappedHornTemplate;
            Driver = from.Driver;
            Segments = from.Segments.ToList();
            Chamber = from.Chamber;
            Radiation = from.Radiation;
        }

        public HornrespRecord Build() => new()
        {
            RecordId = RecordId,
            Comment = Comment,
            SystemType = SystemType,
            TappedHornTemplate = TappedHornTemplate,
            Driver = Driver,
            Segments = Segments.ToArray(),
            Chamber = Chamber,
            Radiation = Radiation,
        };
    }
}

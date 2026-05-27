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

    public DriverParameters Driver { get; init; } = DriverParameters.Default();

    /// <summary>Horn segments, throat-to-mouth (up to four).</summary>
    public IReadOnlyList<HornSegment> Segments { get; init; } = Array.Empty<HornSegment>();

    public ChamberParameters Chamber { get; init; } = ChamberParameters.None();

    public RadiationSettings Radiation { get; init; } = RadiationSettings.Default();

    /// <summary>
    /// A minimal valid design seeded from Hornresp's built-in defaults: the Default Driver plus a
    /// single 100 cm² → 1000 cm², 100 cm exponential horn segment in half-space.
    /// </summary>
    public static HornrespRecord Default() => new()
    {
        RecordId = 1,
        Comment = "Untitled",
        Driver = DriverParameters.Default(),
        Segments = new[]
        {
            new HornSegment
            {
                StartArea = 100.0,
                EndArea = 1000.0,
                Length = 100.0,
                Flare = 1.0,
                Shape = SegmentShape.Exp,
            },
        },
        Chamber = ChamberParameters.None(),
        Radiation = RadiationSettings.Default(),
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
        public DriverParameters Driver;
        public List<HornSegment> Segments;
        public ChamberParameters Chamber;
        public RadiationSettings Radiation;

        public Builder(HornrespRecord? from = null)
        {
            from ??= Default();
            RecordId = from.RecordId;
            Comment = from.Comment;
            Driver = from.Driver;
            Segments = from.Segments.ToList();
            Chamber = from.Chamber;
            Radiation = from.Radiation;
        }

        public HornrespRecord Build() => new()
        {
            RecordId = RecordId,
            Comment = Comment,
            Driver = Driver,
            Segments = Segments.ToArray(),
            Chamber = Chamber,
            Radiation = Radiation,
        };
    }
}

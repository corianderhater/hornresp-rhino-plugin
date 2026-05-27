using Grasshopper.Kernel.Types;
using HornrespBridge.Core.Model;

namespace HornrespBridge.GH.Types;

/// <summary>Grasshopper wrapper for an immutable <see cref="HornrespRecord"/>.</summary>
public sealed class GH_HornrespRecordGoo : GH_Goo<HornrespRecord>
{
    public GH_HornrespRecordGoo() { }
    public GH_HornrespRecordGoo(HornrespRecord value) { Value = value; }

    public override bool IsValid => Value != null;
    public override string TypeName => "Hornresp Record";
    public override string TypeDescription => "A Hornresp loudspeaker design record";

    public override IGH_Goo Duplicate() => new GH_HornrespRecordGoo(Value);

    public override string ToString() =>
        Value == null
            ? "Null Hornresp Record"
            : $"Hornresp Record «{Value.Comment}» — {Value.Segments.Count} segment(s)";
}

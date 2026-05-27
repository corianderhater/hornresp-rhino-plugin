using Grasshopper.Kernel.Types;
using HornrespBridge.Core.Model;

namespace HornrespBridge.GH.Types;

/// <summary>Grasshopper wrapper for a <see cref="ResultSet"/> (one simulation's exported curves).</summary>
public sealed class GH_HornrespResultGoo : GH_Goo<ResultSet>
{
    public GH_HornrespResultGoo() { }
    public GH_HornrespResultGoo(ResultSet value) { Value = value; }

    public override bool IsValid => Value is { IsEmpty: false };
    public override string TypeName => "Hornresp Result";
    public override string TypeDescription => "A set of Hornresp simulation result curves";

    public override IGH_Goo Duplicate() => new GH_HornrespResultGoo(Value);

    public override string ToString() =>
        Value == null
            ? "Null Hornresp Result"
            : $"Hornresp Result — {string.Join(", ", Value.Curves.Keys)}";
}

using Grasshopper.Kernel.Types;
using HornrespBridge.Core.Config;

namespace HornrespBridge.GH.Types;

/// <summary>Grasshopper wrapper for a <see cref="HornrespConfig"/>.</summary>
public sealed class GH_HornrespConfigGoo : GH_Goo<HornrespConfig>
{
    public GH_HornrespConfigGoo() { }
    public GH_HornrespConfigGoo(HornrespConfig value) { Value = value; }

    public override bool IsValid => Value != null;
    public override string TypeName => "Hornresp Config";
    public override string TypeDescription => "Hornresp executable path and Import/Export folders";

    public override IGH_Goo Duplicate() => new GH_HornrespConfigGoo(Value);

    public override string ToString() =>
        Value == null ? "Null Hornresp Config" : $"Hornresp Config — {Value.ExePath}";
}

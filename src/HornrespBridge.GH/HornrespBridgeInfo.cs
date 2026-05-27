using Grasshopper.Kernel;

namespace HornrespBridge.GH;

public sealed class HornrespBridgeInfo : GH_AssemblyInfo
{
    public override string Name => "Hornresp Bridge";
    public override string Description =>
        "Drive Hornresp loudspeaker simulations from Grasshopper: assemble a record, run the " +
        "simulation, export results, and read SPL / impedance / phase / displacement back as data.";
    public override Guid Id => new("3f9c1d54-1b7a-4d2e-9a4f-6f7b2c8e1a01");
    public override string AuthorName => "Paweł Unger";
    public override string AuthorContact => "pawel.unger@outlineai.com";
    public override string Version => "0.1.0";
}

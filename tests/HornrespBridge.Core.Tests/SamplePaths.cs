namespace HornrespBridge.Core.Tests;

/// <summary>Locates the real Hornresp sample files copied into the test output directory.</summary>
internal static class SamplePaths
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "samples");

    public static string Driver(string name) => Path.Combine(Root, "drivers", name);
    public static string Dat(string name) => Path.Combine(Root, "dat", name);
    public static string Export(string name) => Path.Combine(Root, "export", name);
    public static string Import(string name) => Path.Combine(Root, "import", name);
}

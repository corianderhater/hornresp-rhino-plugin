using HornrespBridge.Core.Config;
using Xunit;

namespace HornrespBridge.Core.Tests;

public class HornrespConfigTests
{
    [Fact]
    public void ForExe_derives_working_import_and_export_folders()
    {
        var c = HornrespConfig.ForExe(@"C:\hornresps\Hornresp\Hornresp.exe");

        Assert.Equal(@"C:\hornresps\Hornresp", c.WorkingDir);
        Assert.Equal(@"C:\hornresps\Hornresp\Import", c.ImportDir);
        Assert.Equal(@"C:\hornresps\Hornresp\Export", c.ExportDir);
    }

    [Fact]
    public void WithOverrides_changing_exe_rederives_folders()
    {
        var c = HornrespConfig.ForExe(@"C:\a\Hornresp.exe")
                              .WithOverrides(exePath: @"C:\b\Hornresp.exe");

        Assert.Equal(@"C:\b\Hornresp.exe", c.ExePath);
        Assert.Equal(@"C:\b\Import", c.ImportDir);
        Assert.Equal(@"C:\b\Export", c.ExportDir);
    }

    [Fact]
    public void WithOverrides_explicit_export_dir_takes_precedence()
    {
        var c = HornrespConfig.ForExe(@"C:\a\Hornresp.exe")
                              .WithOverrides(exportDir: @"D:\out");

        Assert.Equal(@"D:\out", c.ExportDir);
        Assert.Equal(@"C:\a\Import", c.ImportDir); // unchanged
    }
}

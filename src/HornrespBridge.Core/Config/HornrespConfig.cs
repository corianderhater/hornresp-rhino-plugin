using System.Text.Json;
using System.Text.Json.Serialization;

namespace HornrespBridge.Core.Config;

/// <summary>
/// Locates the Hornresp executable and its Import/Export folders, with override + persistence.
/// Defaults are seeded from the install discovered on this machine
/// (<c>C:\hornresps\Hornresp\Hornresp.exe</c>) and common alternatives.
/// </summary>
public sealed class HornrespConfig
{
    private static readonly string[] CandidateExePaths =
    {
        @"C:\hornresps\Hornresp\Hornresp.exe",
        @"C:\Hornresp\Hornresp.exe",
    };

    public string ExePath { get; set; } = "";
    public string ImportDir { get; set; } = "";
    public string ExportDir { get; set; } = "";
    public string WorkingDir { get; set; } = "";

    /// <summary>Overall budget for a single launch→import→calculate→export→parse run.</summary>
    public int TimeoutMs { get; set; } = 90_000;

    /// <summary>Kill Hornresp on dispose only if this session launched it.</summary>
    public bool KillOnDispose { get; set; } = false;

    [JsonIgnore]
    public bool IsValid => File.Exists(ExePath);

    /// <summary>
    /// Build a config from the first existing candidate install, falling back to the first
    /// candidate path so the user sees a sensible default to correct.
    /// </summary>
    public static HornrespConfig Detect()
    {
        string? exe = CandidateExePaths.FirstOrDefault(File.Exists)
                      ?? ProbeProgramFiles()
                      ?? CandidateExePaths[0];

        return ForExe(exe);
    }

    /// <summary>Derive Import/Export/Working folders from an executable path.</summary>
    public static HornrespConfig ForExe(string exePath)
    {
        string dir = Path.GetDirectoryName(exePath) ?? "";
        return new HornrespConfig
        {
            ExePath = exePath,
            WorkingDir = dir,
            ImportDir = Path.Combine(dir, "Import"),
            ExportDir = Path.Combine(dir, "Export"),
        };
    }

    private static string? ProbeProgramFiles()
    {
        foreach (var root in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                 })
        {
            if (string.IsNullOrEmpty(root)) continue;
            var candidate = Path.Combine(root, "Hornresp", "Hornresp.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Apply non-empty overrides (e.g. from a Grasshopper Config component) onto a copy.</summary>
    public HornrespConfig WithOverrides(
        string? exePath = null, string? importDir = null, string? exportDir = null, int? timeoutMs = null)
    {
        var c = new HornrespConfig
        {
            ExePath = string.IsNullOrWhiteSpace(exePath) ? ExePath : exePath!,
            ImportDir = ImportDir,
            ExportDir = ExportDir,
            WorkingDir = WorkingDir,
            TimeoutMs = timeoutMs ?? TimeoutMs,
            KillOnDispose = KillOnDispose,
        };

        // If the exe changed and no explicit folders were given, re-derive folders from it.
        if (!string.IsNullOrWhiteSpace(exePath) && c.ExePath != ExePath)
        {
            var derived = ForExe(c.ExePath);
            c.WorkingDir = derived.WorkingDir;
            c.ImportDir = derived.ImportDir;
            c.ExportDir = derived.ExportDir;
        }

        if (!string.IsNullOrWhiteSpace(importDir)) c.ImportDir = importDir!;
        if (!string.IsNullOrWhiteSpace(exportDir)) c.ExportDir = exportDir!;
        return c;
    }

    // ---- Persistence (last-good config) ----------------------------------------------------

    private static string SettingsPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "HornrespBridge", "config.json");

    public static HornrespConfig Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var cfg = JsonSerializer.Deserialize<HornrespConfig>(json);
                if (cfg is { IsValid: true }) return cfg;
            }
        }
        catch
        {
            // Corrupt/locked settings file → fall back to detection.
        }
        return Detect();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Best-effort; never fail a simulation because settings couldn't be written.
        }
    }
}

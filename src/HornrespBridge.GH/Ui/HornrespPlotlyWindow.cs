using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using HornrespBridge.Core.Model;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace HornrespBridge.GH.Ui;

/// <summary>
/// Floating WPF window that hosts a WebView2 control rendering the Hornresp results with
/// <c>plotly.js</c>. The plotly bundle and the HTML chrome live as embedded resources, so the
/// window is fully offline and self-contained.
///
/// <para>One tab per <see cref="ExportType"/>; every wired result is overlaid on each tab.
/// Interaction (zoom, pan, hover, PNG export) is handled by plotly's mode-bar.</para>
///
/// <para>The page is loaded once with <see cref="CoreWebView2.NavigateToString"/>; subsequent
/// data updates call <c>window.updateChart(payload)</c> via <see cref="CoreWebView2.ExecuteScriptAsync"/>,
/// which calls <c>Plotly.react</c> internally — no reload, no flicker.</para>
/// </summary>
internal sealed class HornrespPlotlyWindow : Window
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        // Plotly is happy with either casing but lowercase keeps the payload compact.
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly WebView2 _webView;
    private string? _pendingJson;
    private bool _ready;

    public HornrespPlotlyWindow()
    {
        Title = "Hornresp Plotly Preview";
        Width = 1100;
        Height = 720;

        _webView = new WebView2();
        Content = _webView;

        Loaded += async (_, _) =>
        {
            try { await InitializeWebViewAsync(); }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(this,
                    $"Failed to initialise WebView2:\n\n{ex.Message}\n\n" +
                    "Ensure the Microsoft Edge WebView2 Runtime is installed (preinstalled on Windows 11).",
                    "Hornresp Plotly Preview",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
    }

    private async Task InitializeWebViewAsync()
    {
        // WebView2 defaults its user-data folder to the host EXE directory (Rhino.exe), which is
        // typically not writable. Pin it to LocalAppData so the runtime can always start.
        var userDataFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "HornrespBridge", "WebView2");
        Directory.CreateDirectory(userDataFolder);

        var env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
        await _webView.EnsureCoreWebView2Async(env);

        // Lock the view down: no dev-tools menu, no context menu, no link-following — this is a
        // controlled embedded surface, not a browser.
        var settings = _webView.CoreWebView2.Settings;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDevToolsEnabled = false;
        settings.IsStatusBarEnabled = false;
        settings.IsZoomControlEnabled = false;

        _webView.CoreWebView2.NavigationCompleted += (_, _) =>
        {
            _ready = true;
            if (_pendingJson != null)
            {
                _ = _webView.CoreWebView2.ExecuteScriptAsync($"window.updateChart({_pendingJson})");
                _pendingJson = null;
            }
        };

        var html = BuildHtml();
        _webView.CoreWebView2.NavigateToString(html);
    }

    /// <summary>
    /// Replace the plotted series. Cheap — plotly's <c>react</c> diffs internally. If the page is
    /// still loading we stash the payload and apply it once <c>NavigationCompleted</c> fires.
    /// </summary>
    public void UpdateData(IReadOnlyList<(string Name, ResultSet Result)> series)
    {
        var payload = new List<SeriesDto>(series.Count);
        foreach (var (name, result) in series)
        {
            payload.Add(new SeriesDto
            {
                Name = name,
                Spl = ToCurve(result.Get(ExportType.Spl)),
                Impedance = ToCurve(result.Get(ExportType.Impedance)),
                Phase = ToCurve(result.Get(ExportType.Phase)),
                Displacement = ToCurve(result.Get(ExportType.Displacement)),
            });
        }

        var json = JsonSerializer.Serialize(payload, JsonOpts);
        if (_ready) _ = _webView.CoreWebView2.ExecuteScriptAsync($"window.updateChart({json})");
        else _pendingJson = json;
    }

    private static CurveDto? ToCurve(ResultCurve? curve)
    {
        if (curve == null || curve.Points.Count == 0) return null;
        var f = new double[curve.Points.Count];
        var y = new double[curve.Points.Count];
        for (int i = 0; i < curve.Points.Count; i++)
        {
            f[i] = curve.Points[i].Frequency;
            y[i] = curve.Points[i].Magnitude;
        }
        return new CurveDto { F = f, Y = y };
    }

    private static string BuildHtml()
    {
        var html = ReadEmbedded("Assets.plotly-template.html");
        var js = ReadEmbedded("Assets.plotly-basic.min.js");
        // Use a unique sentinel rather than a regex so the JS source is dropped in verbatim.
        return html.Replace("__PLOTLY_JS__", js);
    }

    private static string ReadEmbedded(string relativeName)
    {
        var asm = typeof(HornrespPlotlyWindow).Assembly;
        var resourceName = $"{asm.GetName().Name}.{relativeName}";
        using var stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"Embedded resource '{resourceName}' not found. Available: " +
                string.Join(", ", asm.GetManifestResourceNames()));
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    // ── Wire payload ────────────────────────────────────────────────────────────────────────

    private sealed class SeriesDto
    {
        public string Name { get; set; } = "";
        public CurveDto? Spl { get; set; }
        public CurveDto? Impedance { get; set; }
        public CurveDto? Phase { get; set; }
        public CurveDto? Displacement { get; set; }
    }

    private sealed class CurveDto
    {
        public double[] F { get; set; } = Array.Empty<double>();
        public double[] Y { get; set; } = Array.Empty<double>();
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using HornrespBridge.Core.Model;
using ScottPlot;
using ScottPlot.WPF;

// Resolve WinForms/WPF type collisions (UseWindowsForms=true is kept because Grasshopper depends on
// it; the preview window is WPF-only so we want the System.Windows.* symbols).
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;

namespace HornrespBridge.GH.Ui;

/// <summary>
/// Floating WPF preview for one or more <see cref="ResultSet"/>s. One tab per
/// <see cref="ExportType"/>; every wired result is overlaid on each tab with a distinct colour.
/// Hovering a plot moves a crosshair to the nearest sample and writes the value to the status bar.
///
/// <para>Owned by <c>GH_HornrespPreview</c>; constructed on the GH solver / UI thread and refreshed
/// in-place when inputs change.</para>
/// </summary>
internal sealed class HornrespPreviewWindow : Window
{
    private readonly Dictionary<ExportType, TabContext> _tabs = new();
    private readonly TextBlock _statusBar;

    /// <summary>
    /// When true and at least two series are wired, the hover readout shows the value of every
    /// series at the cursor's frequency plus the delta from Series 0. When false, only the value of
    /// the single nearest sample is shown.
    /// </summary>
    public bool ShowDelta { get; set; } = true;

    /// <summary>
    /// Tab descriptors. Order matches Hornresp's own Window menu (items 3–8: Acoustical Impedance,
    /// Acoustical Power, Electrical Impedance, Diaphragm Displacement, Phase Response, Group Delay).
    /// Input Parameters / Schematic Diagram aren't data and have no tab.
    /// </summary>
    private static readonly (ExportType Type, string Header, string YLabel, string Unit)[] TabSpecs =
    {
        (ExportType.AcousticalImpedance, "Acoustical Impedance",   "Acoustical Impedance (norm)", "norm"),
        (ExportType.Spl,                 "Acoustical Power",       "SPL (dB)",                    "dB"),
        (ExportType.Impedance,           "Electrical Impedance",   "Impedance (Ω)",               "Ω"),
        (ExportType.Displacement,        "Diaphragm Displacement", "Displacement (mm)",           "mm"),
        (ExportType.Phase,               "Phase Response",         "Phase (°)",                   "°"),
        (ExportType.GroupDelay,          "Group Delay",            "Group Delay (ms)",            "ms"),
    };

    public HornrespPreviewWindow()
    {
        Title = "Hornresp Preview";
        Width = 960;
        Height = 640;

        _statusBar = new TextBlock
        {
            Text = "Hover the plot for a value readout.",
            Padding = new Thickness(8, 4, 8, 4),
            FontFamily = new FontFamily("Consolas"),
            Background = Brushes.WhiteSmoke,
        };

        var tabControl = new TabControl();
        foreach (var spec in TabSpecs)
        {
            var ctx = BuildTab(spec.Type, spec.YLabel, spec.Unit);
            _tabs[spec.Type] = ctx;
            tabControl.Items.Add(new TabItem { Header = spec.Header, Content = ctx.PlotControl });
        }

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(tabControl, 0);
        Grid.SetRow(_statusBar, 1);
        grid.Children.Add(tabControl);
        grid.Children.Add(_statusBar);
        Content = grid;
    }

    /// <summary>
    /// Replace the plotted series across all tabs. Cheap — there's at most ~370 points × 4 tabs ×
    /// however many ResultSets the user wired in.
    /// </summary>
    public void UpdateData(IReadOnlyList<(string Name, ResultSet Result)> series)
    {
        foreach (var ctx in _tabs.Values)
        {
            var p = ctx.PlotControl.Plot;
            p.Clear();
            ctx.Series.Clear();

            foreach (var (name, result) in series)
            {
                var curve = result.Get(ctx.ExportType);
                if (curve == null || curve.Points.Count == 0) continue;

                // Plot Log10(f) on X — ScottPlot 5 has no native log axis; the tick label
                // formatter converts the displayed value back to a frequency in Hz.
                var xs = curve.Frequencies.Select(f => Math.Log10(f)).ToArray();
                var ys = curve.Magnitudes.ToArray();

                var scatter = p.Add.Scatter(xs, ys);
                scatter.LegendText = name;
                ctx.Series.Add((name, xs, ys));
            }

            p.Axes.AutoScale();

            // Re-add the crosshair AFTER AutoScale so it doesn't influence the computed limits.
            ctx.Crosshair = p.Add.Crosshair(0, 0);
            ctx.Crosshair.IsVisible = false;

            ctx.PlotControl.Refresh();
        }
    }

    private TabContext BuildTab(ExportType type, string yAxisLabel, string unit)
    {
        var plot = new WpfPlot();
        var p = plot.Plot;
        p.XLabel("Frequency (Hz)");
        p.YLabel(yAxisLabel);
        p.ShowLegend();

        // ScottPlot 5 log-X idiom: NumericAutomatic with a LogMinorTickGenerator + a label
        // formatter that converts the (log10) tick value back to Hz.
        var minorTickGen = new ScottPlot.TickGenerators.LogMinorTickGenerator();
        p.Axes.Bottom.TickGenerator = new ScottPlot.TickGenerators.NumericAutomatic
        {
            MinorTickGenerator = minorTickGen,
            IntegerTicksOnly = true,
            LabelFormatter = y => $"{Math.Pow(10, y):N0}",
        };

        var crosshair = p.Add.Crosshair(0, 0);
        crosshair.IsVisible = false;

        var ctx = new TabContext(type, plot, crosshair, unit);

        plot.MouseMove += (_, e) => OnMouseMove(ctx, e.GetPosition(plot));
        plot.MouseLeave += (_, _) =>
        {
            ctx.Crosshair.IsVisible = false;
            plot.Refresh();
            _statusBar.Text = "Hover the plot for a value readout.";
        };

        return ctx;
    }

    private void OnMouseMove(TabContext ctx, System.Windows.Point position)
    {
        if (ctx.Series.Count == 0)
        {
            _statusBar.Text = "(no data on this tab)";
            return;
        }

        // WPF reports positions in DIPs (device-independent pixels). ScottPlot's render surface uses
        // physical pixels — at 150/200 % display scaling, feeding DIPs straight in lands the
        // crosshair well to the left of (and above) the actual cursor. Scale by the per-monitor DPI.
        var dpi = VisualTreeHelper.GetDpi(ctx.PlotControl);
        var px = new Pixel(
            (float)(position.X * dpi.DpiScaleX),
            (float)(position.Y * dpi.DpiScaleY));
        var mouseCoord = ctx.PlotControl.Plot.GetCoordinates(px);
        double mouseLogF = mouseCoord.X;

        // Snap to the nearest sample across all series; that anchors the crosshair both visually
        // and as the X-position for any delta lookup we do below.
        double bestDist = double.PositiveInfinity;
        string bestName = "";
        double bestLogF = 0;
        double bestY = 0;
        foreach (var (name, xs, ys) in ctx.Series)
        {
            int idx = NearestIndex(xs, mouseLogF);
            if (idx < 0) continue;
            double dist = Math.Abs(xs[idx] - mouseLogF);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestName = name;
                bestLogF = xs[idx];
                bestY = ys[idx];
            }
        }

        ctx.Crosshair.Position = new Coordinates(bestLogF, bestY);
        ctx.Crosshair.IsVisible = true;
        ctx.PlotControl.Refresh();

        double bestF = Math.Pow(10, bestLogF);
        _statusBar.Text = BuildStatus(ctx, bestLogF, bestF, bestName, bestY);
    }

    /// <summary>
    /// Single-series → just the nearest sample. Multi-series with <see cref="ShowDelta"/> → every
    /// series' value at the anchored X plus a signed delta from Series 0. Multi-series without
    /// ShowDelta → just the nearest hit (old behaviour).
    /// </summary>
    private string BuildStatus(TabContext ctx, double anchorLogF, double anchorF, string nearestName, double nearestY)
    {
        if (ctx.Series.Count <= 1 || !ShowDelta)
            return $"{nearestName}   f = {anchorF,8:N0} Hz    {ctx.Unit} = {nearestY,12:N3}";

        var sb = new System.Text.StringBuilder();
        sb.Append($"f = {anchorF,6:N0} Hz");

        double baseline = double.NaN;
        for (int i = 0; i < ctx.Series.Count; i++)
        {
            var s = ctx.Series[i];
            int idx = NearestIndex(s.Xs, anchorLogF);
            if (idx < 0) continue;
            double y = s.Ys[idx];

            if (i == 0)
            {
                baseline = y;
                sb.Append($"   {s.Name}: {y,8:N2} {ctx.Unit}");
            }
            else
            {
                double delta = y - baseline;
                // Show explicit sign on non-zero deltas; comparing to the baseline is the whole point.
                string fmt = delta >= 0 ? $"+{delta:N2}" : $"{delta:N2}";
                sb.Append($"   {s.Name}: {y,8:N2} (Δ {fmt})");
            }
        }

        return sb.ToString();
    }

    /// <summary>Binary-search the nearest index in a sorted-ascending array.</summary>
    private static int NearestIndex(double[] xs, double target)
    {
        if (xs.Length == 0) return -1;
        int lo = 0, hi = xs.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (xs[mid] < target) lo = mid + 1;
            else hi = mid;
        }
        if (lo > 0 && Math.Abs(xs[lo - 1] - target) < Math.Abs(xs[lo] - target))
            return lo - 1;
        return lo;
    }

    private sealed class TabContext
    {
        public ExportType ExportType { get; }
        public WpfPlot PlotControl { get; }
        public ScottPlot.Plottables.Crosshair Crosshair { get; set; }
        public string Unit { get; }
        public List<(string Name, double[] Xs, double[] Ys)> Series { get; } = new();

        public TabContext(ExportType type, WpfPlot plotControl, ScottPlot.Plottables.Crosshair crosshair, string unit)
        {
            ExportType = type;
            PlotControl = plotControl;
            Crosshair = crosshair;
            Unit = unit;
        }
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using HornrespBridge.Core.Model;
using ScottPlot;
using ScottPlot.WPF;

// Resolve WinForms/WPF type collisions (UseWindowsForms=true is kept because Grasshopper depends on
// it; the preview window is WPF-only so we want the System.Windows.* symbols).
using FontFamily = System.Windows.Media.FontFamily;
using Brushes = System.Windows.Media.Brushes;
using TabControl = System.Windows.Controls.TabControl;
using TabItem = System.Windows.Controls.TabItem;
using CheckBox = System.Windows.Controls.CheckBox;
using RadioButton = System.Windows.Controls.RadioButton;
using GroupBox = System.Windows.Controls.GroupBox;
using Separator = System.Windows.Controls.Separator;
using VerticalAlignment = System.Windows.VerticalAlignment;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Cursors = System.Windows.Input.Cursors;
using Rectangle = System.Windows.Shapes.Rectangle;

namespace HornrespBridge.GH.Ui;

/// <summary>
/// Floating WPF preview for one or more <see cref="ResultSet"/>s. One tab per
/// <see cref="ExportType"/>; every wired result is overlaid on each tab with a distinct colour.
/// Hovering a plot moves a crosshair to the nearest sample and writes the value to the status bar.
///
/// <para>The right-side <em>Series</em> panel lets the user pick which series are plotted (checkbox)
/// and which one is the delta baseline for the hover readout (radio). Selections persist across
/// re-solves as long as the series name (the record's Comment) is stable.</para>
///
/// <para>Owned by <c>GH_HornrespPreview</c>; constructed on the GH solver / UI thread and refreshed
/// in-place when inputs change.</para>
/// </summary>
internal sealed class HornrespPreviewWindow : Window
{
    private readonly Dictionary<ExportType, TabContext> _tabs = new();
    private readonly TextBlock _statusBar;
    private readonly StackPanel _seriesPanel;
    private List<SeriesEntry> _entries = new();

    /// <summary>
    /// When true and at least two series are visible, the hover readout shows the value of every
    /// visible series at the cursor's frequency plus the delta from the selected baseline.
    /// </summary>
    public bool ShowDelta { get; set; } = true;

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
        Width = 1280;
        Height = 760;

        _statusBar = new TextBlock
        {
            Text = "Hover the plot for a value readout.",
            Padding = new Thickness(8, 4, 8, 4),
            FontFamily = new FontFamily("Consolas"),
            Background = Brushes.WhiteSmoke,
            FontSize = 14,
        };

        var tabControl = new TabControl();
        foreach (var spec in TabSpecs)
        {
            var ctx = BuildTab(spec.Type, spec.YLabel, spec.Unit);
            _tabs[spec.Type] = ctx;
            tabControl.Items.Add(new TabItem { Header = spec.Header, Content = ctx.PlotControl });
        }

        _seriesPanel = new StackPanel { Margin = new Thickness(8) };
        var seriesScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _seriesPanel,
        };
        var seriesGroup = new GroupBox
        {
            Header = "Series",
            Content = seriesScroll,
            MinWidth = 320,
            Margin = new Thickness(4, 4, 4, 4),
            FontSize = 14,
        };

        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetRow(tabControl, 0); Grid.SetColumn(tabControl, 0);
        Grid.SetRow(seriesGroup, 0); Grid.SetColumn(seriesGroup, 1);
        Grid.SetRow(_statusBar, 1); Grid.SetColumn(_statusBar, 0); Grid.SetColumnSpan(_statusBar, 2);
        grid.Children.Add(tabControl);
        grid.Children.Add(seriesGroup);
        grid.Children.Add(_statusBar);
        Content = grid;
    }

    /// <summary>
    /// Replace the plotted series across all tabs. Per-name visibility / baseline selections from
    /// previous calls are preserved so toggling a slider upstream doesn't reset the user's choices.
    /// </summary>
    public void UpdateData(IReadOnlyList<(string Name, ResultSet Result)> series)
    {
        // Carry over IsVisible / IsBaseline / Color / Thickness from any existing entry with the
        // same name so the user's choices survive an upstream re-solve.
        var newEntries = new List<SeriesEntry>(series.Count);
        for (int i = 0; i < series.Count; i++)
        {
            string name = series[i].Name;
            var prev = _entries.FirstOrDefault(e => e.Name == name);
            newEntries.Add(new SeriesEntry
            {
                Name = name,
                IsVisible  = prev?.IsVisible  ?? true,
                IsBaseline = prev?.IsBaseline ?? (i == 0),                    // first wired-in is baseline by default
                Color      = prev?.Color      ?? RandomVibrantColor(),
                Thickness  = prev?.Thickness  ?? 2.0,
            });
        }
        // Enforce exactly one baseline (if data went 0 → N after a first solve, the prev list was
        // empty and only entry 0 is marked; if multiple prev entries claimed baseline somehow, take
        // the first).
        if (newEntries.Count > 0 && !newEntries.Any(e => e.IsBaseline))
            newEntries[0].IsBaseline = true;
        bool seenBaseline = false;
        foreach (var e in newEntries)
        {
            if (e.IsBaseline)
            {
                if (seenBaseline) e.IsBaseline = false;
                else seenBaseline = true;
            }
        }
        _entries = newEntries;

        // Rebuild each tab's plottables, tying each scatter to a SeriesEntry so checkbox toggles
        // can later flip its Scatter.IsVisible directly.
        foreach (var ctx in _tabs.Values)
        {
            var p = ctx.PlotControl.Plot;
            p.Clear();
            ctx.Series.Clear();

            for (int i = 0; i < series.Count; i++)
            {
                var (_, result) = series[i];
                var entry = _entries[i];
                var curve = result.Get(ctx.ExportType);
                if (curve == null || curve.Points.Count == 0) continue;

                var xs = curve.Frequencies.Select(f => Math.Log10(f)).ToArray();
                var ys = curve.Magnitudes.ToArray();

                var scatter = p.Add.Scatter(xs, ys);
                scatter.LegendText = entry.Name;
                scatter.IsVisible = entry.IsVisible;
                scatter.Color = entry.Color;
                scatter.LineWidth = (float)entry.Thickness;
                ctx.Series.Add(new TabSeries(entry, scatter, xs, ys));
            }

            p.Axes.AutoScale();
            ctx.Crosshair = p.Add.Crosshair(0, 0);
            ctx.Crosshair.IsVisible = false;
            ctx.PlotControl.Refresh();
        }

        RebuildSeriesPanel();
    }

    // Columns of the series-controls grid. Keep header + row in lockstep with these.
    private const double ColWidthColor     = 36;
    private const double ColWidthShow      = 44;
    private const double ColWidthBase      = 44;
    private const double ColWidthThickness = 110;

    private void RebuildSeriesPanel()
    {
        _seriesPanel.Children.Clear();

        _seriesPanel.Children.Add(BuildHeaderRow());
        _seriesPanel.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });

        // Unique group name per rebuild so leftover radios from a previous panel can't poach events.
        string radioGroup = $"BaselineGroup_{Guid.NewGuid():N}";
        foreach (var entry in _entries)
            _seriesPanel.Children.Add(BuildSeriesRow(entry, radioGroup));
    }

    private static Grid BuildHeaderRow()
    {
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthColor) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthShow) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthBase) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthThickness) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        void AddHeader(string text, int col)
        {
            var t = new TextBlock { Text = text, FontWeight = FontWeights.Bold };
            Grid.SetColumn(t, col);
            header.Children.Add(t);
        }
        AddHeader("Color",     0);
        AddHeader("Show",      1);
        AddHeader("Base",      2);
        AddHeader("Thickness", 3);
        AddHeader("Name",      4);
        return header;
    }

    private Grid BuildSeriesRow(SeriesEntry entry, string radioGroup)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthColor) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthShow) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthBase) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ColWidthThickness) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // ── Color swatch — click to open the system color picker.
        var swatch = new Rectangle
        {
            Width = 22, Height = 22,
            Fill = new SolidColorBrush(ToWpfColor(entry.Color)),
            Stroke = Brushes.Black,
            StrokeThickness = 1,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = "Click to change colour",
        };
        swatch.MouseLeftButtonUp += (_, _) => OpenColorPicker(entry, swatch);
        Grid.SetColumn(swatch, 0);

        // ── Show: include the series in plots and hover.
        var check = new CheckBox
        {
            IsChecked = entry.IsVisible,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        check.Checked   += (_, _) => SetVisible(entry, true);
        check.Unchecked += (_, _) => SetVisible(entry, false);
        Grid.SetColumn(check, 1);

        // ── Base: the crosshair tracks this series and Δ values are computed against it.
        var radio = new RadioButton
        {
            GroupName = radioGroup,
            IsChecked = entry.IsBaseline,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        radio.Checked += (_, _) => SetBaseline(entry);
        Grid.SetColumn(radio, 2);

        // ── Thickness slider 1–10.
        var slider = new Slider
        {
            Minimum = 1,
            Maximum = 10,
            Value = entry.Thickness,
            VerticalAlignment = VerticalAlignment.Center,
            SmallChange = 0.5,
            LargeChange = 1,
            TickFrequency = 1,
            IsSnapToTickEnabled = false,
            Margin = new Thickness(2, 0, 6, 0),
            ToolTip = "Line thickness",
        };
        slider.ValueChanged += (_, e) => SetThickness(entry, e.NewValue);
        Grid.SetColumn(slider, 3);

        // ── Name (the record Comment).
        var label = new TextBlock
        {
            Text = entry.Name,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            FontSize = 14,
        };
        Grid.SetColumn(label, 4);

        row.Children.Add(swatch);
        row.Children.Add(check);
        row.Children.Add(radio);
        row.Children.Add(slider);
        row.Children.Add(label);
        return row;
    }

    private void SetVisible(SeriesEntry entry, bool visible)
    {
        entry.IsVisible = visible;
        UpdateScatterFromEntry(entry, s => s.Scatter.IsVisible = visible);
    }

    private void SetBaseline(SeriesEntry entry)
    {
        foreach (var e in _entries) e.IsBaseline = ReferenceEquals(e, entry);
    }

    private void SetThickness(SeriesEntry entry, double thickness)
    {
        entry.Thickness = thickness;
        UpdateScatterFromEntry(entry, s => s.Scatter.LineWidth = (float)thickness);
    }

    private void OpenColorPicker(SeriesEntry entry, Rectangle swatch)
    {
        using var dialog = new System.Windows.Forms.ColorDialog
        {
            FullOpen = true,
            AnyColor = true,
            Color = System.Drawing.Color.FromArgb(entry.Color.A, entry.Color.R, entry.Color.G, entry.Color.B),
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;

        var picked = dialog.Color;
        entry.Color = new ScottPlot.Color(picked.R, picked.G, picked.B, picked.A);
        UpdateScatterFromEntry(entry, s => s.Scatter.Color = entry.Color);
        swatch.Fill = new SolidColorBrush(ToWpfColor(entry.Color));
    }

    /// <summary>Apply <paramref name="apply"/> to every tab's TabSeries that's bound to <paramref name="entry"/>, then refresh.</summary>
    private void UpdateScatterFromEntry(SeriesEntry entry, Action<TabSeries> apply)
    {
        foreach (var ctx in _tabs.Values)
        {
            foreach (var s in ctx.Series)
            {
                if (!ReferenceEquals(s.Entry, entry)) continue;
                apply(s);
                ctx.PlotControl.Refresh();
                break;
            }
        }
    }

    private static System.Windows.Media.Color ToWpfColor(ScottPlot.Color c) =>
        System.Windows.Media.Color.FromArgb(c.A, c.R, c.G, c.B);

    private TabContext BuildTab(ExportType type, string yAxisLabel, string unit)
    {
        var plot = new WpfPlot();
        var p = plot.Plot;
        p.XLabel("Frequency (Hz)");
        p.YLabel(yAxisLabel);
        p.ShowLegend();

        // 4K-friendly: ScottPlot's defaults (~12pt) render tiny on a high-DPI screen. Roughly 2× makes
        // both the axis title and tick numbers legible at normal viewing distance.
        const float TitleFontPx = 24f;
        const float TickFontPx = 22f;
        const float LegendFontPx = 22f;
        p.Axes.Bottom.Label.FontSize = TitleFontPx;
        p.Axes.Left.Label.FontSize = TitleFontPx;
        p.Axes.Bottom.TickLabelStyle.FontSize = TickFontPx;
        p.Axes.Left.TickLabelStyle.FontSize = TickFontPx;
        p.Legend.FontSize = LegendFontPx;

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
        var visible = ctx.Series.Where(s => s.Entry.IsVisible).ToList();
        if (visible.Count == 0)
        {
            _statusBar.Text = "(no visible series on this tab)";
            return;
        }

        // WPF reports positions in DIPs (device-independent pixels); ScottPlot's render surface uses
        // physical pixels — scale by DPI so the snap point sits under the cursor on high-DPI screens.
        var dpi = VisualTreeHelper.GetDpi(ctx.PlotControl);
        var px = new Pixel(
            (float)(position.X * dpi.DpiScaleX),
            (float)(position.Y * dpi.DpiScaleY));
        var mouseCoord = ctx.PlotControl.Plot.GetCoordinates(px);
        double mouseLogF = mouseCoord.X;

        // The crosshair *follows the baseline series*: snap to the nearest sample on that curve
        // specifically, so the crosshair traces its shape as the user moves the mouse. Only if the
        // baseline isn't visible (or doesn't exist on this tab) do we fall back to the closest
        // visible series so the readout still works.
        TabSeries? anchor = visible.FirstOrDefault(s => s.Entry.IsBaseline);
        int anchorIdx = -1;
        if (anchor != null)
            anchorIdx = NearestIndex(anchor.Xs, mouseLogF);

        if (anchor is null || anchorIdx < 0)
        {
            double bestDist = double.PositiveInfinity;
            foreach (var s in visible)
            {
                int idx = NearestIndex(s.Xs, mouseLogF);
                if (idx < 0) continue;
                double dist = Math.Abs(s.Xs[idx] - mouseLogF);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    anchor = s;
                    anchorIdx = idx;
                }
            }
        }
        if (anchor is null || anchorIdx < 0)
        {
            _statusBar.Text = "(no visible data)";
            return;
        }

        double anchorLogF = anchor.Xs[anchorIdx];
        double anchorY = anchor.Ys[anchorIdx];
        ctx.Crosshair.Position = new Coordinates(anchorLogF, anchorY);
        ctx.Crosshair.IsVisible = true;
        ctx.PlotControl.Refresh();

        double anchorF = Math.Pow(10, anchorLogF);
        _statusBar.Text = BuildStatus(ctx, anchorLogF, anchorF, anchor, anchorY, visible);
    }

    /// <summary>
    /// Single visible series → just the nearest sample. Multi-series with <see cref="ShowDelta"/>
    /// → every visible series' value at the anchored X plus a signed delta from the baseline
    /// series. Multi-series without ShowDelta → just the nearest hit.
    /// </summary>
    private string BuildStatus(TabContext ctx, double anchorLogF, double anchorF, TabSeries nearest, double nearestY, List<TabSeries> visible)
    {
        if (visible.Count <= 1 || !ShowDelta)
            return $"{nearest.Entry.Name}   f = {anchorF,8:N0} Hz    {ctx.Unit} = {nearestY,12:N3}";

        var sb = new System.Text.StringBuilder();
        sb.Append($"f = {anchorF,6:N0} Hz");

        // Look up the baseline series' value at the anchor X. If the baseline is hidden or absent
        // we fall back to showing values without deltas.
        double? baselineY = null;
        TabSeries? baseSeries = visible.FirstOrDefault(s => s.Entry.IsBaseline);
        if (baseSeries is not null)
        {
            int idx = NearestIndex(baseSeries.Xs, anchorLogF);
            if (idx >= 0) baselineY = baseSeries.Ys[idx];
        }

        foreach (var s in visible)
        {
            int idx = NearestIndex(s.Xs, anchorLogF);
            if (idx < 0) continue;
            double y = s.Ys[idx];

            if (ReferenceEquals(s, baseSeries))
            {
                sb.Append($"   {s.Entry.Name}: {y,8:N2} {ctx.Unit}  [base]");
            }
            else if (baselineY.HasValue)
            {
                double delta = y - baselineY.Value;
                string fmt = delta >= 0 ? $"+{delta:N2}" : $"{delta:N2}";
                sb.Append($"   {s.Entry.Name}: {y,8:N2} (Δ {fmt})");
            }
            else
            {
                sb.Append($"   {s.Entry.Name}: {y,8:N2}");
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

    /// <summary>Per-series persistent state — survives re-solves so user choices don't reset on slider tweaks.</summary>
    private sealed class SeriesEntry
    {
        public string Name = "";
        public bool IsVisible = true;
        public bool IsBaseline;
        public ScottPlot.Color Color = ScottPlot.Colors.Black;
        public double Thickness = 2.0;
    }

    private static readonly Random _rng = new();

    /// <summary>
    /// Pick a vibrant default color for a new series — random hue with fixed saturation/value so it
    /// stays legible against the white plot background and never lands in a washed-out or near-black
    /// range. The user can still override per series via the color swatch in the side panel.
    /// </summary>
    private static ScottPlot.Color RandomVibrantColor()
    {
        double h = _rng.NextDouble() * 360.0;
        const double s = 0.75;
        const double v = 0.85;
        double c = v * s;
        double hh = h / 60.0;
        double x = c * (1 - Math.Abs(hh % 2 - 1));
        double r = 0, g = 0, b = 0;
        switch ((int)hh)
        {
            case 0: r = c; g = x; break;
            case 1: r = x; g = c; break;
            case 2: g = c; b = x; break;
            case 3: g = x; b = c; break;
            case 4: r = x; b = c; break;
            default: r = c; b = x; break;
        }
        double m = v - c;
        return new ScottPlot.Color(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }

    /// <summary>Per-tab, per-series binding: the entry + its plottable + cached X/Y arrays for hover.</summary>
    private sealed class TabSeries
    {
        public SeriesEntry Entry { get; }
        public ScottPlot.Plottables.Scatter Scatter { get; }
        public double[] Xs { get; }
        public double[] Ys { get; }

        public TabSeries(SeriesEntry entry, ScottPlot.Plottables.Scatter scatter, double[] xs, double[] ys)
        {
            Entry = entry; Scatter = scatter; Xs = xs; Ys = ys;
        }
    }

    private sealed class TabContext
    {
        public ExportType ExportType { get; }
        public WpfPlot PlotControl { get; }
        public ScottPlot.Plottables.Crosshair Crosshair { get; set; }
        public string Unit { get; }
        public List<TabSeries> Series { get; } = new();

        public TabContext(ExportType type, WpfPlot plotControl, ScottPlot.Plottables.Crosshair crosshair, string unit)
        {
            ExportType = type;
            PlotControl = plotControl;
            Crosshair = crosshair;
            Unit = unit;
        }
    }
}

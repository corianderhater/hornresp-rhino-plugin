using Grasshopper.Kernel;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;
using HornrespBridge.GH.Ui;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Opens (or refreshes) a floating WPF window that renders one or more Hornresp
/// <see cref="ResultSet"/>s with <c>plotly.js</c> in an embedded WebView2 control. Mirrors the
/// ScottPlot <c>GH_HornrespPreview</c> component but trades the native chart for plotly's richer
/// interaction (zoom box, hover-everywhere, PNG export) — useful for closer inspection of a design.
/// </summary>
public sealed class GH_HornrespPlotlyPreview : GH_Component
{
    private HornrespPlotlyWindow? _window;

    public GH_HornrespPlotlyPreview()
        : base("Plotly Preview (Hornresp)", "HrPlotly",
               "Open a floating chart window that overlays one or more Hornresp result curves " +
               "using plotly.js inside an embedded browser. Provides zoom box, unified hover, " +
               "and PNG export via the plotly mode-bar.",
               "Hornresp", "Visualize")
    {
    }

    public override Guid ComponentGuid => new("7e3d52a1-8b94-4f6c-aa15-2d61c4f08e93");
    public override GH_Exposure Exposure => GH_Exposure.primary;

    protected override void RegisterInputParams(GH_InputParamManager pManager)
    {
        pManager.AddGenericParameter("Result", "R",
            "One or more Hornresp simulation results — each becomes a series overlaid on every tab.",
            GH_ParamAccess.list);
        pManager.AddTextParameter("Names", "N",
            "Optional series labels, one per Result. Defaults to 'Series 0', 'Series 1', …",
            GH_ParamAccess.list);
        pManager.AddBooleanParameter("Show", "S",
            "Open / refresh the preview window when true; close it when false.",
            GH_ParamAccess.item, true);

        pManager[1].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        // No outputs — side-effect component (like Bake).
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        var goos = new List<GH_HornrespResultGoo>();
        DA.GetDataList(0, goos);

        var names = new List<string>();
        DA.GetDataList(1, names);

        bool show = true;
        DA.GetData(2, ref show);

        if (!show)
        {
            CloseWindow();
            return;
        }

        var series = new List<(string Name, ResultSet Result)>();
        for (int i = 0; i < goos.Count; i++)
        {
            if (goos[i]?.Value is not { } resultSet || resultSet.IsEmpty) continue;
            string name;
            if (i < names.Count && !string.IsNullOrWhiteSpace(names[i]))
                name = names[i];
            else if (!string.IsNullOrWhiteSpace(resultSet.Name))
                name = resultSet.Name;   // record.Comment carried through HornrespSession
            else
                name = $"Series {i}";
            series.Add((name, resultSet));
        }

        if (series.Count == 0)
        {
            AddRuntimeMessage(GH_RuntimeMessageLevel.Remark,
                "No non-empty results wired in — nothing to preview.");
            return;
        }

        if (_window == null)
        {
            _window = new HornrespPlotlyWindow();
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        else if (!_window.IsVisible)
        {
            _window.Show();
        }

        _window.UpdateData(series);
    }

    public override void RemovedFromDocument(GH_Document document)
    {
        CloseWindow();
        base.RemovedFromDocument(document);
    }

    private void CloseWindow()
    {
        if (_window == null) return;
        try { _window.Close(); }
        catch { /* Window already disposed — nothing to do. */ }
        _window = null;
    }
}

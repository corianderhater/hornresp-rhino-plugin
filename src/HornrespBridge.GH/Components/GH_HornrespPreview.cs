using Grasshopper.Kernel;
using HornrespBridge.Core.Model;
using HornrespBridge.GH.Types;
using HornrespBridge.GH.Ui;

namespace HornrespBridge.GH.Components;

/// <summary>
/// Opens (or refreshes) a floating WPF window that plots one or more Hornresp <see cref="ResultSet"/>s,
/// overlaid per <see cref="ExportType"/> tab, with a hover-readout crosshair. Pure side-effect
/// component — no Grasshopper outputs.
/// </summary>
public sealed class GH_HornrespPreview : GH_Component
{
    private HornrespPreviewWindow? _window;

    public GH_HornrespPreview()
        : base("Preview (Hornresp)", "HrPreview",
               "Open a floating chart window that overlays one or more Hornresp result curves. " +
               "Wire several Result outputs to compare designs; hover the plot for value readouts.",
               "Hornresp", "Visualize")
    {
    }

    public override Guid ComponentGuid => new("c2e6a4b8-7d12-4e9f-9b03-1a8c5d62f4b1");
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
        pManager.AddBooleanParameter("Show Δ", "Δ",
            "When at least two Results are wired in, show every series' value at the cursor X " +
            "plus a signed delta from Series 0 in the status bar.",
            GH_ParamAccess.item, true);

        pManager[1].Optional = true;
    }

    protected override void RegisterOutputParams(GH_OutputParamManager pManager)
    {
        // No outputs — this is a side-effect component (like Bake).
    }

    protected override void SolveInstance(IGH_DataAccess DA)
    {
        var goos = new List<GH_HornrespResultGoo>();
        DA.GetDataList(0, goos);

        var names = new List<string>();
        DA.GetDataList(1, names);

        bool show = true;
        DA.GetData(2, ref show);

        bool showDelta = true;
        DA.GetData(3, ref showDelta);

        if (!show)
        {
            CloseWindow();
            return;
        }

        // Build the series payload — pair each non-empty ResultSet with a name. Priority:
        //   1. an explicit override in the Names list, if the user wired one in
        //   2. the result's own Name (carried over from the source record's Comment)
        //   3. "Series N" as a last-resort placeholder
        var series = new List<(string Name, ResultSet Result)>();
        for (int i = 0; i < goos.Count; i++)
        {
            if (goos[i]?.Value is not { } resultSet || resultSet.IsEmpty) continue;
            string name;
            if (i < names.Count && !string.IsNullOrWhiteSpace(names[i]))
                name = names[i];
            else if (!string.IsNullOrWhiteSpace(resultSet.Name))
                name = resultSet.Name;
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
            _window = new HornrespPreviewWindow();
            // User closed the window via its X — drop our reference so the next Show=true reopens it.
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        else if (!_window.IsVisible)
        {
            _window.Show();
        }

        _window.ShowDelta = showDelta;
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

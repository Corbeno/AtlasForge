using Avalonia.Controls;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Adds label and node visibility controls to View.</summary>
public sealed class DisplayPlugin : IAtlasPlugin, IVertexDisplay
{
    public bool Nodes { get; private set; }
    public event Action? Changed;
    internal Labels labelsLayer = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Service<IVertexDisplay>(this);
        p.On(EditorEvent.Starting, e =>
        {
            labelsLayer = new(e) { Names = e.Preferences.Get("Labels", true) };
            Nodes = e.Preferences.Get("Nodes", true);
        });
        p.Overlay("display.labels", 200, (e, dc) => labelsLayer.Draw(e, dc));
        p.Add("display", UiSlot.ViewMenu, DisplayControls, 10);
    }

    /// <summary>Creates the Labels and Nodes checkboxes and applies changes to the map.</summary>
    Control DisplayControls(Editor editor)
    {
        var labels = Toggle("Labels", labelsLayer.Names, v =>
        {
            labelsLayer.Names = v;
            editor.SetPreference("Labels", v);
            editor.Surface.InvalidateVisual();
        });
        var nodes = Toggle("Nodes", Nodes, v =>
        {
            Nodes = v;
            Changed?.Invoke();
            editor.SetPreference("Nodes", v);
            editor.Map.RequestNextFrameRendering();
        });
        ToolTip.SetTip(
            nodes,
            $"Untagged vertices appear from zoom {RenderMetrics.VertexZoom}.\nWhite vertices belong to one way, gray vertices are shared, and rings mark tagged nodes."
        );
        return Col(5, Section("Map display"), Row(24, labels, nodes));
    }
}

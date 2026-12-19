using Avalonia.Controls;
using static AtlasForge.Ui;

namespace AtlasForge;

/// <summary>Adds label and node visibility controls to View.</summary>
public sealed class DisplayPlugin : IAtlasPlugin
{
    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.On(EditorEvent.Starting, e =>
        {
            e.Surface.Names = e.Preferences.Get("Labels", true);
            e.Map.Nodes = e.Preferences.Get("Nodes", true);
        });
        p.Add("display", UiSlot.ViewMenu, DisplayControls, 10);
    }

    /// <summary>Creates the Labels and Nodes checkboxes and applies changes to the map.</summary>
    Control DisplayControls(Editor editor)
    {
        var labels = Toggle("Labels", editor.Surface.Names, v =>
        {
            editor.Surface.Names = v;
            editor.SetPreference("Labels", v);
            editor.Surface.InvalidateVisual();
        });
        var nodes = Toggle("Nodes", editor.Map.Nodes, v =>
        {
            editor.Map.Nodes = v;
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

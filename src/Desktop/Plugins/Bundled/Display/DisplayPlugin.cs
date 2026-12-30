using System.Text.Json;
using Avalonia.Controls;
using static AtlasForge.Ui;

namespace AtlasForge;

internal enum NodeMode
{
    Adaptive,
    Always,
    OnHover,
    Hidden,
}

/// <summary>Adds label and node visibility controls to Settings.</summary>
public sealed class DisplayPlugin : IAtlasPlugin, IVertexDisplay
{
    internal static NodeMode ReadNodes(PluginPreferences preferences)
    {
        var saved = preferences.Get("Nodes", default(JsonElement));
        if (saved.ValueKind == JsonValueKind.False)
            return NodeMode.Hidden;
        return
            saved.ValueKind == JsonValueKind.String
            && Enum.TryParse<NodeMode>(saved.GetString(), out var mode)
            && Enum.IsDefined(mode)
            ? mode
            : NodeMode.Adaptive;
    }

    internal NodeMode Nodes { get; private set; }
    const double FullDetailZoom = 19;

    public bool ShowHoverHandles => Nodes != NodeMode.Hidden;

    public double? NodeDetail(double zoom) =>
        Nodes switch
        {
            NodeMode.Always => 1,
            NodeMode.Adaptive => Math.Clamp(
                (zoom - Camera.EditingZoom) / (FullDetailZoom - Camera.EditingZoom),
                0,
                1
            ),
            _ => null,
        };

    public event Action? Changed;
    internal Labels labelsLayer = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Service<IVertexDisplay>(this);
        p.On(EditorEvent.Starting, e =>
        {
            labelsLayer = new(e) { Names = e.Preferences.Get("Labels", true) };
            Nodes = ReadNodes(e.Preferences);
        });
        p.Overlay(
            "display.labels",
            200,
            (e, dc) => labelsLayer.Draw(e, dc),
            (_, point) => labelsLayer.Pick(point)
        );
        p.Settings("display", "Display", DisplayControls, 15, "globe");
    }

    /// <summary>Creates the map display controls and applies changes to the map.</summary>
    Control DisplayControls(Editor editor)
    {
        var labels = Toggle("Labels", labelsLayer.Names, v =>
        {
            labelsLayer.Names = v;
            editor.SetPreference("Labels", v);
            editor.Surface.InvalidateVisual();
        });
        var choices = new Avalonia.Controls.Primitives.UniformGrid
        {
            Columns = 2,
            Rows = 2,
            ColumnSpacing = 10,
            RowSpacing = 10,
        };
        void Add(NodeMode mode, string title, string description)
        {
            var choice = new NodeChoice(mode, title, description);
            choice.AttachedToVisualTree += (_, _) => choice.IsChecked = Nodes == mode;
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked != true || Nodes == mode)
                    return;
                Nodes = mode;
                Changed?.Invoke();
                editor.SetPreference("Nodes", Nodes.ToString());
                editor.Surface.InvalidateVisual();
                editor.Map.RequestNextFrameRendering();
            };
            choices.Children.Add(choice);
        }
        Add(NodeMode.Adaptive, "Adaptive", "Fewer dots as you zoom out.");
        Add(NodeMode.Always, "Always visible", "Show all points and junctions.");
        Add(NodeMode.OnHover, "On hover", "Reveal nodes under the pointer.");
        Add(NodeMode.Hidden, "Hidden", "Only show handles while editing.");
        return Col(
            10,
            labels,
            Section("Nodes"),
            choices,
            Note("Selection and snapping work in all four modes.")
        );
    }
}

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

/// <summary>Controls map labels, node visibility and rendering statistics.</summary>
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
    const string StatsKey = "display.renderingStats";
    RenderingStats stats = null!;

    /// <inheritdoc/>
    public void Configure(PluginBuilder p)
    {
        p.Service<IVertexDisplay>(this);
        p.On(EditorEvent.Starting, e =>
        {
            labelsLayer = new(e) { Names = e.Preferences.Get("Labels", true) };
            Nodes = ReadNodes(e.Preferences);
            stats = new RenderingStats(e);
            stats.SetEnabled(e.Preferences.Get(StatsKey, false));
        });
        p.MeshObserver("display.labels", (_, mesh) => labelsLayer.Cache.Prepare(mesh));
        p.On(EditorEvent.DocumentReplaced, e =>
            labelsLayer.Cache.Reset(
                e.Camera,
                labelsLayer.Names,
                e.DocumentLifetime,
                e.Doc.Index.Cells.Count()
            )
        );
        p.On(EditorEvent.Closed, _ =>
        {
            stats?.SetEnabled(false);
            labelsLayer?.Dispose();
        });
        p.Add(StatsKey, UiSlot.Map, _ => stats, 500);
        p.Input((_, args) => stats.Input(args), priority: 1100);
        p.On(EditorEvent.ViewChanged, _ => stats.ViewChanged());
        p.Overlay(
            "display.labels",
            200,
            (e, dc) => labelsLayer.Draw(e, dc),
            (_, point) => labelsLayer.Pick(point)
        );
        p.Settings("display", "Display", DisplayControls, 15, "globe");
    }

    Control DisplayControls(Editor editor)
    {
        var labels = Toggle("Labels", labelsLayer.Names, v =>
        {
            labelsLayer.Names = v;
            editor.SetPreference("Labels", v);
            editor.Surface.InvalidateVisual();
        });
        var rendering = Toggle("Rendering statistics", stats.IsVisible, enabled =>
        {
            stats.SetEnabled(enabled);
            editor.SetPreference(StatsKey, enabled);
        });
        ToolTip.SetTip(
            rendering,
            "Show map redraws and window updates per second, average intervals, the longest map gap, "
                + "and average time from pointer input to the start of map drawing. Excludes GPU and display latency."
        );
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
            Row(24, labels, rendering),
            Section("Nodes"),
            choices,
            Note("Selection and snapping work in all four modes.")
        );
    }
}

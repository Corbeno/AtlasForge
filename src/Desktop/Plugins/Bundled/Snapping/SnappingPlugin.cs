using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace AtlasForge;

/// <summary>Prefer nearby nodes, then look for the closest segment.</summary>
public sealed class SnappingPlugin : IAtlasPlugin, ISnappingService
{
    bool enabled = true;

    /// <inheritdoc/>
    public void Configure(PluginBuilder plugin)
    {
        plugin.Service<ISnappingService>(this);
        plugin.On(EditorEvent.Starting, editor => enabled = editor.Preferences.Get("Snap", true));
    }

    /// <inheritdoc/>
    public Control CreateSettings(Editor editor)
    {
        var toggle = Ui.Toggle("Snap to nodes and ways", enabled, value =>
        {
            enabled = value;
            editor.SetPreference("Snap", value);
        });
        ToolTip.SetTip(toggle, "Hold Alt or Shift to bypass snapping while drawing or dragging a node.");
        return toggle;
    }

    /// <inheritdoc/>
    public SnapHit? Find(Document document, SnapQuery query)
    {
        if (!enabled || (query.Modifiers & (KeyModifiers.Alt | KeyModifiers.Shift)) != 0)
            return null;
        var p = query.Position;
        var radius = query.Radius;
        var parents = query.Moving is { } key
            ? document.Users(key).Where(k => k.Type == Kind.Way).ToHashSet()
            : null;
        var bounds = new Rect(p, default(Size)).Inflate(radius);
        SnapHit? best = null;
        var distance = radius;
        foreach (var shape in document.Index.Intersecting(bounds))
        {
            var id = shape.Data.Key;
            if (id.Type == Kind.Node)
            {
                var d = (shape.Data.Position - p).ToVector().Length;
                if (
                    id == query.Moving
                    || d >= (best?.Segment == 0 ? distance : radius)
                    || parents != null && document.Users(id).Any(parents.Contains)
                )
                    continue;
                distance = d;
                best = new(id, shape.Data.Position);
            }
            else if (
                !query.NodesOnly
                && best?.Segment != 0
                && id.Type == Kind.Way
                && id != query.Extending
                && parents?.Contains(id) != true
            )
            {
                for (int i = 1; i < shape.Points.Length; i++)
                {
                    var a = shape.Points[i - 1];
                    var b = shape.Points[i];
                    var q = Shape.Closest(p, a, b);
                    var d = (q - p).ToVector().Length;
                    if (d >= distance || q == a || q == b)
                        continue;
                    best = new(id, q, i);
                    distance = d;
                }
            }
        }
        return best;
    }
}

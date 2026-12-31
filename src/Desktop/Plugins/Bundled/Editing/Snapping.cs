using Avalonia;
using Avalonia.Input;

namespace AtlasForge;

/// <summary>A vertex or edge on the current map. Edge indices start at one, zero denotes a node.</summary>
public sealed record SnapTarget(Shape Shape, Point Position, int Segment = 0)
{
    /// <summary>True for a direct hit on a node.</summary>
    public bool IsNode => Segment == 0;

    // Resolve the provider's answer against current geometry before any topology edit.
    internal static SnapTarget? Resolve(Document doc, SnapQuery query, SnapHit? hit)
    {
        if (
            hit == null
            || !doc.Index.Shapes.TryGetValue(hit.Key, out var shape)
            || hit.Key == query.Moving
            || !(Geometry.Length(hit.Position - query.Position) <= query.Radius)
        )
            return null;
        if (hit.Key.Type == Kind.Node)
            return
                hit.Segment == 0
                && hit.Position == shape.Data.Position
                && (
                    query.Moving is not { } moving
                    || !doc.Users(moving).Where(k => k.Type == Kind.Way).Intersect(doc.Users(hit.Key)).Any()
                )
                ? new(shape, hit.Position)
                : null;
        if (
            query.NodesOnly
            || hit.Key.Type != Kind.Way
            || hit.Key == query.Extending
            || hit.Segment <= 0
            || hit.Segment >= shape.Points.Length
            || query.Moving is { } node && doc.Users(node).Contains(hit.Key)
        )
            return null;
        var a = shape.Points[hit.Segment - 1];
        var b = shape.Points[hit.Segment];
        var foot = Shape.Closest(hit.Position, a, b);
        return foot != a && foot != b && Geometry.Length(foot - hit.Position) < 1e-7
            ? new(shape, hit.Position, hit.Segment)
            : null;
    }

    internal bool MatchesEdge(Document doc) =>
        doc.Index.Shapes.TryGetValue(Shape.Data.Key, out var current)
        && current.Data == Shape.Data
        && current.Points[Segment - 1] == Shape.Points[Segment - 1]
        && current.Points[Segment] == Shape.Points[Segment];

    internal Feature Insert(Feature node) =>
        Shape.Data with
        {
            Nodes = Shape.Data.Nodes.Insert(Segment, node.Key.Id),
        };

    /// <summary>Insert vertices in segment order, returning each changed way once.</summary>
    public static IEnumerable<Feature> InsertDraft(IEnumerable<(Feature Node, SnapTarget Hit)> hits)
    {
        foreach (var group in hits.GroupBy(pair => pair.Hit.Shape.Data.Key))
        {
            var shape = group.First().Hit.Shape;
            var ids = new List<long>(shape.Data.Nodes.Length + group.Count());
            var index = 0;
            foreach (
                var (node, hit) in group
                    .OrderBy(pair => pair.Hit.Segment)
                    .ThenBy(pair => Geometry.Length(pair.Hit.Position - shape.Points[pair.Hit.Segment - 1]))
            )
            {
                while (index < hit.Segment)
                    ids.Add(shape.Data.Nodes[index++]);
                ids.Add(node.Key.Id);
            }
            while (index < shape.Data.Nodes.Length)
                ids.Add(shape.Data.Nodes[index++]);
            yield return shape.Data with
            {
                Nodes = [.. ids],
            };
        }
    }
}

public sealed partial class EditingPlugin
{
    readonly Dictionary<Key, SnapTarget> edgeHits = [];
    SnapTarget? previewSnap;

    void ClearDraft()
    {
        ClearLinePreview();
        Draft.Clear();
        edgeHits.Clear();
        previewSnap = null;
    }

    Func<SnapQuery, SnapHit?>? snapping;

    SnapTarget? Target(Point p, KeyModifiers mods)
    {
        var query = new SnapQuery(
            p,
            UiMetrics.SnapRadius / editor.Camera.Scale,
            mods,
            Drag?.Key,
            extension?.Key
        );
        return SnapTarget.Resolve(editor.Doc, query, snapping?.Invoke(query));
    }

    void PreviewDrag(Point delta, KeyModifiers mods)
    {
        var p = Mercator.Clamp(Drag!.Position + delta / editor.Camera.Scale);
        previewSnap = Target(p, mods);
        DragAt = previewSnap?.Position ?? p;
        editor.Hover = previewSnap?.Shape;
    }

    void Drop(Feature node, PointerReleasedEventArgs e)
    {
        PreviewDrag(e.GetPosition(editor.Surface) - editor.PressPosition, e.KeyModifiers);
        var hit = previewSnap;
        Drag = null;
        EndMotion();
        previewSnap = null;
        editor.Hover = null;
        try
        {
            if (hit is { IsNode: true })
            {
                var edit = new FeatureEdit(editor.Doc, [hit.Shape.Data.Key, node.Key]);
                edit.MergeDraggedNode();
                Save(edit);
                return;
            }
            var moved = node with { Position = DragAt };
            editor.Commit(hit == null ? [moved] : [moved, hit.Insert(moved)], node.Key, origin: pluginId);
        }
        catch (InvalidOperationException ex)
        {
            _ = editor.Alert("Cannot connect node", ex.Message);
        }
    }
}

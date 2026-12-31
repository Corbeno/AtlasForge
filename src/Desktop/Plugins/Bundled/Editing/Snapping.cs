using Avalonia;
using Avalonia.Input;

namespace AtlasForge;

internal sealed record SnapTarget(Shape Shape, Point Position, int Segment = 0)
{
    public bool IsNode => Segment == 0;

    public static SnapTarget? Find(
        Document doc,
        Point p,
        double radius,
        Key? moving = null,
        Key? extending = null
    )
    {
        var parents = moving is { } key ? doc.Users(key).Where(k => k.Type == Kind.Way).ToHashSet() : null;
        var bounds = new Rect(p, default(Size)).Inflate(radius);
        SnapTarget? best = null;
        var distance = radius;
        foreach (var shape in doc.Index.Intersecting(bounds))
        {
            var id = shape.Data.Key;
            if (id.Type == Kind.Node)
            {
                var d = (shape.Data.Position - p).ToVector().Length;
                if (
                    id == moving
                    || d >= (best?.IsNode == true ? distance : radius)
                    || parents != null && doc.Users(id).Any(parents.Contains)
                )
                    continue;
                distance = d;
                best = new(shape, shape.Data.Position);
            }
            else if (
                best?.IsNode != true
                && id.Type == Kind.Way
                && id != extending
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
                    best = new(shape, q, i);
                    distance = d;
                }
            }
        }
        return best;
    }

    public bool MatchesEdge(Document doc) =>
        doc.Index.Shapes.TryGetValue(Shape.Data.Key, out var current)
        && current.Data == Shape.Data
        && current.Points[Segment - 1] == Shape.Points[Segment - 1]
        && current.Points[Segment] == Shape.Points[Segment];

    public Feature Insert(Feature node) =>
        Shape.Data with
        {
            Nodes = Shape.Data.Nodes.Insert(Segment, node.Key.Id),
        };

    // Multiple draft vertices may land on the same edge in either drawing direction.
    public static IEnumerable<Feature> InsertDraft(IEnumerable<(Feature Node, SnapTarget Hit)> hits)
    {
        foreach (var group in hits.GroupBy(pair => pair.Hit.Shape.Data.Key))
        {
            var shape = group.First().Hit.Shape;
            var ids = shape.Data.Nodes.ToList();
            foreach (
                var (node, hit) in group
                    .OrderByDescending(pair => pair.Hit.Segment)
                    .ThenByDescending(pair =>
                        (pair.Node.Position - shape.Points[pair.Hit.Segment - 1]).ToVector().Length
                    )
            )
                ids.Insert(hit.Segment, node.Key.Id);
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

    bool CanSnap(KeyModifiers mods) => snap && (mods & (BypassSnap | KeyModifiers.Shift)) == 0;

    SnapTarget? Target(Point p, KeyModifiers mods) =>
        CanSnap(mods)
            ? SnapTarget.Find(
                editor.Doc,
                p,
                UiMetrics.SnapRadius / editor.Camera.Scale,
                Drag?.Key,
                extension?.Key
            )
            : null;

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
                edit.Combine();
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

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using static AtlasForge.Theme;

namespace AtlasForge;

// Resolve both sides against the same save point, even when a way and its vertices were deleted together.
internal sealed class ChangeGeometry(Document doc)
{
    readonly Dictionary<Key, Feature?> originals = doc.UnsavedChanges.ToDictionary(
        e => (e.Before ?? e.After!).Key,
        e => e.Before
    );

    Feature? Resolve(Key key, bool before) =>
        before && originals.TryGetValue(key, out var original) ? original : doc.Find(key);

    // Several edited vertices can lead to the same way.
    HashSet<Key> Targets()
    {
        var targets = originals.Keys.ToHashSet();
        foreach (var key in originals.Keys)
        {
            if (key.Type != Kind.Node)
                continue;
            foreach (var parent in doc.Users(key))
            {
                if (parent.Type != Kind.Way)
                    continue;
                targets.Add(parent);
                targets.Remove(key);
            }
        }

        // Deleted vertices no longer have entries in the live parent index.
        foreach (var original in originals.Values)
            if (original?.Key.Type == Kind.Way)
                foreach (var id in original.Nodes)
                    if (doc.Find(Key.N(id)) == null)
                        targets.Remove(Key.N(id));

        return targets;
    }

    public IEnumerable<Change> Groups()
    {
        foreach (var key in Targets().OrderBy(k => k.Type).ThenBy(k => k.Id))
        {
            var before = Resolve(key, true);
            var after = Resolve(key, false);
            var edit = new Edit(before, after);
            if (key.Type != Kind.Way)
            {
                yield return new(edit);
                continue;
            }

            // Keep vertex order and include removed nodes from the saved way, once per ring.
            var ids = (after?.Nodes ?? []).Concat(
                (before?.Nodes ?? []).Where(id => doc.Find(Key.N(id)) == null)
            );
            yield return new Change(edit)
            {
                NodeEdits = ids.Distinct()
                    .Select(Key.N)
                    .Where(originals.ContainsKey)
                    .Select(node => new Change(new(originals[node], doc.Find(node)), key))
                    .ToArray(),
            };
        }
    }

    public IEnumerable<ChangePreview> Previews()
    {
        foreach (var key in Targets())
        {
            var before = Resolve(key, true);
            var after = Resolve(key, false);
            var movements = new List<Movement>();
            if (key.Type == Kind.Node && before != null && after != null && before.Position != after.Position)
                movements.Add(new(key, before.Position, after.Position));
            if (key.Type == Kind.Way)
            {
                var previousNodes = (before?.Nodes ?? []).ToHashSet();
                foreach (var id in (after?.Nodes ?? []).Distinct())
                {
                    var node = Key.N(id);
                    if (!originals.TryGetValue(node, out var original))
                        continue;
                    if (
                        previousNodes.Contains(id)
                        && original != null
                        && doc.Find(node) is { } currentNode
                        && currentNode.Position != original.Position
                    )
                        movements.Add(new(node, original.Position, currentNode.Position));
                }

                // Count unchanged vertices too. A closed ring repeats its first node.
                if (
                    movements.Count > 0
                    && movements.Count == previousNodes.Count
                    && after != null
                    && previousNodes.SetEquals(after.Nodes)
                    && IsTranslation(movements)
                )
                {
                    var from = Shape.Extent(movements.Select(m => m.From)).Center;
                    var to = Shape.Extent(movements.Select(m => m.To)).Center;
                    movements = [new(key, from, to)];
                }
            }

            Point[][] Lines(Feature? feature, bool saved) =>
                feature == null
                    ? []
                    : Paths(feature, saved).Where(p => key.Type != Kind.Way || p.Length > 1).ToArray();
            var old = Lines(before, true);
            var current = Lines(after, false);
            if (
                old.Length == current.Length
                && old.Select((p, i) => p.AsSpan().SequenceEqual(current[i])).All(equal => equal)
            )
                old = [];
            yield return new(key, old, current, before == null, movements);
        }
    }

    static bool IsTranslation(List<Movement> movements)
    {
        // Allow rounding when subtracting large Mercator coordinates.
        const double tolerance = 1e-7;
        var delta = movements[0].To - movements[0].From;
        return movements.All(m => ((m.To - m.From) - delta).ToVector().Length <= tolerance);
    }

    public IEnumerable<Point[]> Paths(Feature feature, bool before)
    {
        if (feature.Key.Type == Kind.Node)
        {
            yield return [feature.Position];
            yield break;
        }
        if (feature.Key.Type == Kind.Relation)
        {
            foreach (var member in feature.Members)
                if (member.Ref.Type != Kind.Relation && Resolve(member.Ref, before) is { } child)
                    foreach (var path in Paths(child, before))
                        yield return path;
            yield break;
        }
        var points = new List<Point>();
        foreach (var id in feature.Nodes)
        {
            if (Resolve(Key.N(id), before) is { } node)
                points.Add(node.Position);
            else if (points.Count > 0)
            {
                yield return points.ToArray();
                points.Clear();
            }
        }
        if (points.Count > 0)
            yield return points.ToArray();
    }
}

internal readonly record struct Movement(Key Key, Point From, Point To);

internal sealed record ChangePreview(
    Key Key,
    Point[][] Previous,
    Point[][] Current,
    bool Added,
    List<Movement> Movements
);

internal sealed class ChangeOverlay(Editor editor) : Control
{
    readonly Camera camera = editor.Camera;
    Shape? previousHover;

    public void UpdatePointer(Shape? hover, IPendingOperation? operation)
    {
        if (IsVisible && (previousHover != hover || operation != null))
            InvalidateVisual();
        previousHover = hover;
    }

    internal static readonly IBrush Modified = new SolidColorBrush(Color.Parse("#FFC857"));
    static readonly Pen previous = new(Warn, 3, DashStyle.Dash);
    static readonly Pen connector = new(Warn, 2, DashStyle.Dash);
    static readonly Pen added = new(Mint, 4);
    static readonly Pen modified = new(Modified, 4);
    static readonly Pen outline = new(AtlasForge.Theme.Base, 7);
    readonly List<(Key? Current, Point[] Points, Pen Style, Rect Bounds)> paths = new();
    public bool ShowAll;

    public void Clear() => paths.Clear();

    public void Rebuild(ChangeGeometry geometry)
    {
        paths.Clear();
        var connected = new HashSet<Key>();
        foreach (var preview in geometry.Previews())
        {
            void Add(Point[] points, Pen pen, Key? current = null) =>
                paths.Add((current, points, pen, Shape.Extent(points)));
            foreach (var path in preview.Previous)
                Add(path, previous);
            foreach (var path in preview.Current)
                Add(path, preview.Added ? added : modified, preview.Key);
            foreach (var movement in preview.Movements)
                if (connected.Add(movement.Key))
                    Add([movement.From, movement.To], connector);
        }
        paths.Sort((a, b) => Rank(a).CompareTo(Rank(b)));
        InvalidateVisual();

        static int Rank((Key? Current, Point[] Points, Pen Style, Rect Bounds) path) =>
            (path.Points.Length == 1 ? 2 : 0)
            + (
                path.Style == previous ? 0
                : path.Style == connector ? 2
                : 1
            );
    }

    // The GL handles and interactive selection are already painted beneath this control.
    // Clip all diff strokes together so halos, old outlines and connectors also clear the handles.
    CombinedGeometry? NodeClip(Rect view)
    {
        if (camera.Overview)
            return null;
        var holes = new StreamGeometry();
        bool any = false;
        using (var g = holes.Open())
        {
            g.SetFillRule(FillRule.NonZero);
            void Protect(Point point, double radius)
            {
                if (!view.Contains(point))
                    return;
                any = true;
                var center = camera.Screen(point);
                var left = center - new Point(radius, 0);
                var right = center + new Point(radius, 0);
                var size = new Size(radius, radius);
                g.BeginFigure(left, true);
                g.ArcTo(right, size, 0, false, SweepDirection.Clockwise);
                g.ArcTo(left, size, 0, false, SweepDirection.Clockwise);
                g.EndFigure(true);
            }
            if (editor.HasRenderPass("line") && camera.Zoom >= Camera.EditingZoom)
            {
                bool vertices = RenderMetrics.IsVisibleAtZoom(
                    StrokeLayer.Vertex,
                    camera.Zoom,
                    editor.GetService<IVertexDisplay>()?.Nodes == true
                );
                foreach (var node in editor.Doc.Index.Enclosed(view))
                    if (
                        node.Key.Type == Kind.Node
                        && (vertices || node.Tags.Count > 0)
                        && !editor.Doc.Index.Shapes[node.Key].HoverOnly
                    )
                        Protect(node.Position, node.Tags.Count > 0 ? 6.5 : 5);
            }
            foreach (var key in editor.Selection)
                if (editor.Doc.Index.Shapes.TryGetValue(key, out var selected))
                    foreach (var point in selected.Points)
                        Protect(point, 6);
            if (editor.Hover is { } hover)
            {
                void ProtectWay(Shape way)
                {
                    foreach (var point in way.Points)
                        Protect(point, 5);
                }
                if (hover.Data.Key.Type == Kind.Node)
                    Protect(hover.Data.Position, 5);
                if (editor.GetService<IVertexDisplay>()?.Nodes != false && editor.PendingOperation == null)
                {
                    if (hover.Data.Key.Type == Kind.Way)
                        ProtectWay(hover);
                    else
                        foreach (var parent in editor.Doc.Users(hover.Data.Key))
                            if (
                                parent.Type == Kind.Way
                                && editor.Doc.Index.Shapes.TryGetValue(parent, out var way)
                            )
                                ProtectWay(way);
                }
            }
            foreach (var point in editor.PendingOperation?.PreviewPoints ?? [])
                Protect(point, 6);
        }
        return any
            ? new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new RectangleGeometry(new Rect(Bounds.Size)),
                holes
            )
            : null;
    }

    public override void Render(DrawingContext context)
    {
        if (!ShowAll || paths.Count == 0)
            return;
        // Leave selected features to the normal map selection renderer.
        bool Selected(Key? current) =>
            !camera.Overview
            && current is { } key
            && (editor.Selection.Contains(key) || editor.Doc.Index.IsHidden(key));
        var view = camera.View.Inflate(14 / camera.Scale);
        // Keep the spatial query local even when the viewport contains thousands of nodes.
        var area = default(Rect);
        foreach (var (current, _, _, bounds) in paths)
        {
            if (Selected(current))
                continue;
            var visible = view.Intersect(bounds.Inflate(14 / camera.Scale));
            if (visible.Width > 0 && visible.Height > 0)
                area = area.Width == 0 ? visible : area.Union(visible);
        }
        if (area.Width == 0)
            return;
        var clip = NodeClip(area);
        using var mask = clip == null ? (IDisposable?)null : context.PushGeometryClip(clip);
        foreach (var (current, points, style, bounds) in paths)
        {
            if (Selected(current) || !view.Intersects(bounds.Inflate(1 / camera.Scale)))
                continue;
            var p = camera.Screen(points[0]);
            if (points.Length == 1)
            {
                context.DrawEllipse(null, outline, p, 8, 8);
                context.DrawEllipse(null, style, p, 8, 8);
                continue;
            }
            for (int i = 1; i < points.Length; i++)
            {
                var next = camera.Screen(points[i]);
                if (style != previous && style != connector)
                    context.DrawLine(outline, p, next);
                context.DrawLine(style, p, next);
                p = next;
            }
        }
    }
}

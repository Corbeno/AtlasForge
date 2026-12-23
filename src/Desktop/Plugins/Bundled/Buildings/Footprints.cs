using Avalonia;

namespace AtlasForge;

// Only IDs allocated by this tool in this document qualify, including after undo/redo.
internal sealed class Footprints
{
    readonly HashSet<Key> created = [];

    internal record Plan(Point[] Points, List<Key> Joined);

    internal Plan? Preview(
        Document doc,
        Point[] corners,
        IReadOnlyDictionary<string, string> tags,
        bool merge
    )
    {
        if (corners.Length != 4 || corners.Any(p => Mercator.Clamp(p) != p))
            return null;
        var box = Shape.Extent(corners);
        IEnumerable<Shape> Candidates()
        {
            foreach (var shape in doc.Index.Intersecting(box))
            {
                var way = shape.Data;
                var key = way.Key;
                if (
                    !way.Closed
                    || !created.Contains(key)
                    || way.Tags.Count != tags.Count
                    || tags.Any(t => way.Get(t.Key) != t.Value)
                    || doc.Users(key).Any()
                )
                    continue;
                if (
                    way
                        .Nodes.Select(Key.N)
                        .Any(k =>
                            !created.Contains(k)
                            || doc.Find(k)?.Tags.Count != 0
                            || doc.Users(k).Any(parent => parent != key)
                        )
                )
                    continue;
                yield return shape;
            }
        }
        var points = PolygonUnion.Join(corners, merge ? Candidates() : [], out var joined);
        return points == null ? null : new(points, joined);
    }

    internal EditTransaction Stage(Document doc, Plan plan, IReadOnlyDictionary<string, string> tags)
    {
        var edit = doc.BeginTransaction("buildings");
        foreach (var key in plan.Joined)
        {
            var prior = doc.Find(key)!;
            edit.Delete(prior);
            foreach (var id in prior.Nodes.Distinct())
                edit.Delete(doc.Find(Key.N(id))!);
        }
        var nodes = plan.Points.Select(doc.Node).ToArray();
        var way = doc.Way(nodes.Select(n => n.Key.Id).Append(nodes[0].Key.Id).ToArray(), true) with
        {
            Tags = tags,
        };
        foreach (var feature in nodes.Append(way))
        {
            created.Add(feature.Key);
            edit.Put(feature);
        }
        return edit;
    }
}

internal static class Walls
{
    // Prefer a corner even when the pointer is closer to its adjoining wall.
    internal static Point? SnapPosition(SpatialIndex index, Point target, double scale, Point? start = null)
    {
        var radius = UiMetrics.SnapRadius / scale;
        var cornerDistance = radius;
        var edgeDistance = radius;
        Point? corner = null;
        Point? edge = null;
        foreach (var shape in index.Intersecting(new Rect(target, default(Size)).Inflate(radius)))
        {
            if (!shape.Data.Closed || !Osm.IsBuilding(shape.Data))
                continue;
            for (int i = 1; i < shape.Points.Length; i++)
            {
                var a = shape.Points[i - 1];
                if (start is { } origin && (a - origin).ToVector().Length * scale < 1)
                    continue;
                var distance = (a - target).ToVector().Length;
                if (distance <= cornerDistance)
                {
                    corner = a;
                    cornerDistance = distance;
                }
                // Only the first click can land anywhere on an edge.
                if (start != null || corner != null)
                    continue;
                var closest = Shape.Closest(target, a, shape.Points[i]);
                distance = (closest - target).ToVector().Length;
                if (distance <= edgeDistance)
                {
                    edge = closest;
                    edgeDistance = distance;
                }
            }
        }
        return corner ?? edge;
    }

    internal static Point? Snap(SpatialIndex index, Point start, Point target, double scale) =>
        Snap(index, start, target, scale, out _);

    internal static Point? Snap(
        SpatialIndex index,
        Point start,
        Point target,
        double scale,
        out bool atCorner
    )
    {
        atCorner = false;
        if (SnapPosition(index, target, scale, start) is { } corner)
        {
            atCorner = true;
            return corner;
        }
        // Away from corners, borrow only the edge's direction.
        var length = (target - start).ToVector().Length;
        var radius = UiMetrics.SnapRadius / scale;
        if (length < radius)
            return null;
        var limit = length * Math.Sin(7 * Math.PI / 180);
        var best = double.PositiveInfinity;
        Point? snapped = null;
        var bounds = new Rect(start, target).Normalize().Inflate(radius);
        foreach (var shape in index.Intersecting(bounds))
        {
            if (!shape.Data.Closed || !Osm.IsBuilding(shape.Data))
                continue;
            for (int i = 1; i < shape.Points.Length; i++)
            {
                var a = shape.Points[i - 1];
                var b = shape.Points[i];
                if (a == b)
                    continue;
                var end = Along(start, target, b - a);
                var correction = (end - target).ToVector().Length;
                if (correction > limit)
                    continue;
                // Distance between the two parallel segments, including extensions past a corner.
                var distance = Math.Min(
                    Math.Min(Distance(start, a, b), Distance(end, a, b)),
                    Math.Min(Distance(a, start, end), Distance(b, start, end))
                );
                var score = distance + correction;
                if (distance > radius || score >= best)
                    continue;
                best = score;
                snapped = end;
            }
        }
        // Parallel alignment can put the visible endpoint well away from the pointer.
        if (snapped is { } endPoint && SnapPosition(index, endPoint, scale, start) is { } vertex)
        {
            atCorner = true;
            return vertex;
        }
        return snapped;

        static double Distance(Point p, Point a, Point b) => (Shape.Closest(p, a, b) - p).ToVector().Length;
    }

    internal static Point Along(Point origin, Point target, Point axis)
    {
        var delta = target - origin;
        var scale = (delta.X * axis.X + delta.Y * axis.Y) / (axis.X * axis.X + axis.Y * axis.Y);
        return origin + axis * scale;
    }

    internal static Point Square(Point a, Point b, Point target)
    {
        var axis = b - a;
        if (axis == default)
            return target;
        var parallel = Along(b, target, axis);
        var perpendicular = target - (parallel - b);
        return (parallel - b).ToVector().Length > (perpendicular - b).ToVector().Length
            ? parallel
            : perpendicular;
    }

    internal static Point SnapClosure(Point start, Point last, Point end, double scale)
    {
        if (last == end)
            return end;
        // The foot of the perpendicular from the start is the exact closing corner.
        var corner = Along(last, start, end - last);
        const double radius = 20;
        var offset = (corner - end).ToVector().Length;
        if (offset * scale > radius || offset >= (end - last).ToVector().Length)
            return end;
        return (corner - start).ToVector().Length < 1e-6 ? start : corner;
    }

    internal static Point[] Rectangle(Point start, Point wall, Point opposite)
    {
        if (wall == start)
            return [];
        var offset = opposite - Along(start, opposite, wall - start);
        if (offset.ToVector().Length < 1e-7)
            return [];
        return [start, wall, wall + offset, start + offset];
    }
}

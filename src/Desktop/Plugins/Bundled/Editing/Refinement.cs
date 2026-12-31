using Avalonia;

namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    static double Cross(Point a, Point b) => a.X * b.Y - a.Y * b.X;

    static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y;

    static Point Normal(Point delta)
    {
        var length = Geometry.Length(delta);
        if (length < 1e-8)
            throw new InvalidOperationException("A segment has zero length.");
        return new Point(-delta.Y, delta.X) / length;
    }

    static void CheckPath(Point[] points, bool closed)
    {
        if (
            points.Length < (closed ? 4 : 2)
            || points.Any(p => !double.IsFinite(p.X + p.Y) || Mercator.Clamp(p) != p)
        )
            throw new InvalidOperationException("Keep the geometry inside the map.");
        for (int i = 1; i < points.Length; i++)
        {
            if (Geometry.Length(points[i] - points[i - 1]) < 1e-8)
                throw new InvalidOperationException("This would collapse an edge.");
        }
        if (closed)
        {
            if (points[0] != points[^1])
                throw new InvalidOperationException("Keep the boundary closed.");
            Osm.MultipolygonRoles([points]);
        }
    }

    bool Protected(Feature w, long id) =>
        Node(id).Tags.Count > 0 || doc.Users(Key.N(id)).Any(k => k != w.Key);

    public Point[] Simplify(double tolerance)
    {
        var w = SingleWay();
        var points = Path(w);
        var repeated = w.Nodes.GroupBy(id => id).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var keep = new bool[points.Length];
        keep[0] = keep[^1] = true;
        var intervals = new Stack<(int Start, int End)>();
        int first = 0;
        for (int i = 1; i < points.Length; i++)
        {
            if (!keep[i] && !Protected(w, w.Nodes[i]) && !repeated.Contains(w.Nodes[i]))
                continue;
            keep[i] = true;
            intervals.Push((first, i));
            first = i;
        }
        // Bound the maximum deviation between anchors, including tagged and shared nodes.
        while (intervals.TryPop(out var pair))
        {
            var (a, b) = pair;
            var max = tolerance;
            int split = -1;
            for (int i = a + 1; i < b; i++)
            {
                var d = Geometry.Length(points[i] - Shape.Closest(points[i], points[a], points[b]));
                if (d <= max)
                    continue;
                split = i;
                max = d;
            }
            if (split < 0)
                continue;
            keep[split] = true;
            intervals.Push((a, split));
            intervals.Push((split, b));
        }
        var result = points.Where((_, i) => keep[i]).ToArray();
        if (result.Length == points.Length)
            return result;
        CheckPath(result, w.Closed);
        for (int i = 1; i < keep.Length - 1; i++)
        {
            if (!keep[i])
            {
                var n = Node(w.Nodes[i]);
                removed[n.Key] = n;
            }
        }
        Put(w with { Nodes = [.. w.Nodes.Where((_, i) => keep[i])] });
        return result;
    }

    public void Distribute()
    {
        var nodes = Selected();
        if (nodes.Length == 1 && nodes[0].Key.Type == Kind.Way && !nodes[0].Closed)
            nodes = nodes[0].Nodes.Select(Node).ToArray();
        else if (nodes.All(n => n.Key.Type == Kind.Node))
        {
            var box = Shape.Extent(nodes.Select(n => n.Position));
            nodes = nodes.OrderBy(n => box.Width >= box.Height ? n.Position.X : n.Position.Y).ToArray();
        }
        else
            throw new InvalidOperationException("Select nodes or an open way.");
        if (nodes.Length < 3 || nodes.DistinctBy(n => n.Key).Count() != nodes.Length)
            throw new InvalidOperationException("Select at least three distinct nodes.");
        var step = (nodes[^1].Position - nodes[0].Position) / (nodes.Length - 1);
        if (Geometry.Length(step) < 1e-8)
            throw new InvalidOperationException("Choose distinct endpoints.");
        Position(
            nodes,
            nodes
                .Select((n, i) => i == nodes.Length - 1 ? n.Position : nodes[0].Position + step * i)
                .ToArray()
        );
    }

    public void Arc()
    {
        var create = selection.Count == 3 && selection.All(k => k.Type == Kind.Node);
        var w = create ? NewWay(selection.Select(k => k.Id).ToArray()) : SingleWay();
        if (w.Nodes.Length != 3 || w.Closed)
            throw new InvalidOperationException(
                "Choose a three-node way or select start, middle and end nodes."
            );
        var path = Path(w);
        var a = path[1] - path[0];
        var b = path[2] - path[0];
        var det = 2 * Cross(a, b);
        if (Math.Abs(det) < 1e-10)
            throw new InvalidOperationException("Choose three non-collinear vertices.");
        var center =
            path[0] + new Point(b.Y * Dot(a, a) - a.Y * Dot(b, b), a.X * Dot(b, b) - b.X * Dot(a, a)) / det;
        var ids = new List<long> { w.Nodes[0] };
        for (int i = 1; i < 3; i++)
        {
            var radius = path[i - 1] - center;
            var sweep = Geometry.Angle(path[i] - center) - Geometry.Angle(radius);
            if (sweep * det < 0)
                sweep += Math.Sign(det) * Math.Tau;
            int count = Math.Max(2, (int)Math.Ceiling(Math.Abs(sweep) * 18 / Math.PI));
            for (int j = 1; j < count; j++)
            {
                var n = NewNode(center + Geometry.Rotate(radius, sweep * j / count));
                Put(n);
                ids.Add(n.Key.Id);
            }
            ids.Add(w.Nodes[i]);
        }
        var changed = w with { Nodes = [.. ids] };
        CheckPath(Path(changed), false);
        Put(changed);
        Focus = [w.Key];
    }

    public Point[] Offset(int edge, Point cursor, bool parallel, bool extend)
    {
        var w = SingleWay();
        var path = Path(w);
        if (edge < 1 || edge >= path.Length)
            throw new InvalidOperationException("Choose an edge.");
        var normal = Normal(path[edge] - path[edge - 1]);
        var distance = Dot(cursor - path[edge], normal);
        if (Math.Abs(distance) < 1e-8)
            throw new InvalidOperationException("Move away from the edge.");
        if (parallel)
            return Parallel(w, path, distance);
        return Extrude(w, path, edge, normal * distance, extend);
    }

    Point[] Parallel(Feature w, Point[] path, double distance)
    {
        int count = path.Length - (w.Closed ? 1 : 0);
        var ids = new List<long>();
        for (int i = 0; i < count; i++)
        {
            var before = path[i] - path[(i + count - 1) % count];
            var after = path[(i + 1) % count] - path[i];
            var left = Normal(!w.Closed && i == 0 ? after : before);
            var right = Normal(!w.Closed && i == count - 1 ? before : after);
            var divisor = 1 + Dot(left, right);
            if (divisor < 0.02)
                throw new InvalidOperationException("The bend is too sharp for a parallel copy.");
            var n = NewNode(path[i] + (left + right) * (distance / divisor));
            Put(n);
            ids.Add(n.Key.Id);
        }
        if (w.Closed)
            ids.Add(ids[0]);
        var copy = NewWay(ids.ToArray());
        var result = Path(copy);
        CheckPath(result, w.Closed);
        for (int i = 1; i < result.Length; i++)
            if (Dot(result[i] - result[i - 1], path[i] - path[i - 1]) <= 0)
                throw new InvalidOperationException("Reduce the offset to avoid folding an edge.");
        Put(copy);
        Focus = [copy.Key];
        return result;
    }

    Point[] Extrude(Feature w, Point[] path, int edge, Point delta, bool extend)
    {
        var one = path[edge - 1] + delta;
        var two = path[edge] + delta;
        if (extend || path.Length == 2)
        {
            var first = NewNode(one);
            var second = NewNode(two);
            Put(first);
            Put(second);
            w = w with { Nodes = w.Nodes.InsertRange(edge, new[] { first.Key.Id, second.Key.Id }) };
            Put(w);
        }
        else
        {
            if (Protected(w, w.Nodes[edge - 1]) || Protected(w, w.Nodes[edge]))
                throw new InvalidOperationException(
                    "Hold Shift to leave shared or tagged endpoints in place."
                );
            Position([Node(w.Nodes[edge - 1]), Node(w.Nodes[edge])], [one, two]);
        }
        var outline = Path(w);
        CheckPath(outline, w.Closed);
        return outline;
    }

    public Point[] Refine(Point p, bool insert, bool remove)
    {
        var w = SingleWay();
        var path = Path(w);
        if (insert)
        {
            var (edge, _, _) = Nearest(path, p);
            var n = NewNode(p);
            Put(n);
            w = w with { Nodes = w.Nodes.Insert(edge, n.Key.Id) };
            Put(w);
        }
        else
        {
            var i = Enumerable.Range(0, path.Length).MinBy(i => Geometry.Length(path[i] - p));
            var n = Node(w.Nodes[i]);
            if (remove)
            {
                if (Protected(w, n.Key.Id))
                    throw new InvalidOperationException("Keep shared or tagged vertices.");
                w = w with { Nodes = [.. Valid(w, w.Nodes.Where(id => id != n.Key.Id))] };
                removed[n.Key] = n;
                Put(w);
            }
            else
            {
                Position([n], [p]);
                if (!preview)
                    foreach (var parent in Ways(n.Key).Where(f => f.Key != w.Key))
                        CheckPath(Path(parent), parent.Closed);
            }
        }
        var result = Path(w);
        CheckPath(result, w.Closed);
        return result;
    }

    public static Point AngleSnap(Point origin, Point p, double basis)
    {
        var delta = p - origin;
        const double step = Math.PI / 4;
        var angle = basis + Math.Round((Geometry.Angle(delta) - basis) / step) * step;
        return origin + Geometry.Rotate(new(Geometry.Length(delta), 0), angle);
    }
}

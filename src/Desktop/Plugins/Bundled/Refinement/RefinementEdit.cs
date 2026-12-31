using Avalonia;

namespace AtlasForge;

internal sealed class RefinementEdit(Document document, IReadOnlyList<Key> keys, bool isPreview = false)
    : SelectionEdit(document, keys, isPreview)
{
    static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y;

    static Point Normal(Point delta)
    {
        var length = Geometry.Length(delta);
        if (length < 1e-8)
            throw new InvalidOperationException("A segment has zero length.");
        return new Point(-delta.Y, delta.X) / length;
    }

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
                Remove(n);
            }
        }
        Put(w with { Nodes = [.. w.Nodes.Where((_, i) => keep[i])] });
        return result;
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
        var result = new Point[path.Length];
        for (int i = 0; i < count; i++)
        {
            var before = path[i] - path[(i + count - 1) % count];
            var after = path[(i + 1) % count] - path[i];
            var left = Normal(!w.Closed && i == 0 ? after : before);
            var right = Normal(!w.Closed && i == count - 1 ? before : after);
            var divisor = 1 + Dot(left, right);
            if (divisor < 0.02)
                throw new InvalidOperationException("The bend is too sharp for a parallel copy.");
            result[i] = path[i] + (left + right) * (distance / divisor);
        }
        if (w.Closed)
            result[^1] = result[0];
        CheckPath(result, w.Closed);
        for (int i = 1; i < result.Length; i++)
            if (Dot(result[i] - result[i - 1], path[i] - path[i - 1]) <= 0)
                throw new InvalidOperationException("Reduce the offset to avoid folding an edge.");
        // Pointer moves only need the offset line. Create OSM objects once on commit.
        if (!preview)
        {
            var ids = new long[result.Length];
            for (int i = 0; i < count; i++)
            {
                var node = NewNode(result[i]);
                Put(node);
                ids[i] = node.Key.Id;
            }
            if (w.Closed)
                ids[^1] = ids[0];
            var copy = NewWay(ids);
            Put(copy);
            Focus = [copy.Key];
        }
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

    internal static int NearestVertex(IReadOnlyList<Point> points, Point cursor)
    {
        var nearest = 0;
        var shortest = double.PositiveInfinity;
        for (int i = 0; i < points.Count; i++)
        {
            var delta = points[i] - cursor;
            var distance = Dot(delta, delta);
            if (distance >= shortest)
                continue;
            nearest = i;
            shortest = distance;
        }
        return nearest;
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
            var i = NearestVertex(path, p);
            var n = Node(w.Nodes[i]);
            if (remove)
            {
                if (Protected(w, n.Key.Id))
                    throw new InvalidOperationException("Keep shared or tagged vertices.");
                w = w with { Nodes = [.. Valid(w, w.Nodes.Where(id => id != n.Key.Id))] };
                Remove(n);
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

    public void DeleteSegment(int edge)
    {
        var w = SingleWay();
        Independent(w);
        if (edge < 1 || edge >= w.Nodes.Length || doc.IsArea(w))
            throw new InvalidOperationException("Choose an edge of a line.");
        var ids = w.Nodes.ToArray();
        if (w.Closed)
        {
            Put(w with { Nodes = [.. Valid(w, ids[edge..^1].Concat(ids[..edge]), true)] });
            return;
        }
        var left = ids[..edge];
        var right = ids[edge..];

        if (left.Length == 1 && right.Length == 1)
        {
            DeleteSegmentEnd(left[0], w);
            DeleteSegmentEnd(right[0], w);
            Remove(w);
            Focus = [];
            return;
        }
        if (left.Length == 1 || right.Length == 1)
        {
            DeleteSegmentEnd(left.Length == 1 ? left[0] : right[0], w);
            Put(w with { Nodes = [.. Valid(w, left.Length == 1 ? right : left, true)] });
            return;
        }
        Pieces(w, left, right);
    }

    void DeleteSegmentEnd(long id, Feature way)
    {
        var node = Node(id);
        if (
            node.Tags.Count == 0
            && !way.Nodes.Skip(1).SkipLast(1).Contains(id)
            && doc.Users(node.Key).All(k => k == way.Key)
        )
            Remove(node);
    }

    void Pieces(Feature way, long[] left, long[] right)
    {
        var second = NewWay(Valid(way, right, true)) with { Tags = new Dictionary<string, string>(way.Tags) };
        Put(way with { Nodes = [.. Valid(way, left, true)] });
        Put(second);
        UpdateSplitParents(way, [Get(way.Key), second]);
        Focus = [way.Key, second.Key];
    }

    public void SplitHere(Point p, double radius)
    {
        var w = SingleWay();
        var path = Path(w);
        var (edge, q, d) = Nearest(path, p);
        if (edge == 0 || w.Closed || d > radius)
            throw new InvalidOperationException("Click an open line.");
        var ids = w.Nodes.ToArray();
        if (q == path[edge - 1] || q == path[edge])
        {
            var i = q == path[edge] ? edge : edge - 1;
            Pieces(w, ids[..(i + 1)], ids[i..]);
            return;
        }
        var n = NewNode(q);
        Put(n);
        Pieces(w, [.. ids[..edge], n.Key.Id], [n.Key.Id, .. ids[edge..]]);
    }
}

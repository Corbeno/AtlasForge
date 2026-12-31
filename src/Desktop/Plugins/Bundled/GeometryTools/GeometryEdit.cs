using Avalonia;

namespace AtlasForge;

internal enum ReshapeMode
{
    Square,
    Straighten,
    Circularize,
}

internal sealed class GeometryEdit(Document document, IReadOnlyList<Key> keys) : SelectionEdit(document, keys)
{
    public void Reshape(ReshapeMode command)
    {
        var features = Selected();
        if (command == ReshapeMode.Square && features.Any(f => f.Key.Type != Kind.Way))
            return;
        if (features.All(f => f.Key.Type == Kind.Node))
        {
            if (features.Length == 1 && command == ReshapeMode.Straighten)
            {
                var n = features[0];
                var ways = Ways(n.Key);
                if (ways.Length != 1)
                    throw new InvalidOperationException("Select a vertex on one way.");
                var w = ways[0];
                var i = w.Nodes.IndexOf(n.Key.Id);
                if (!w.Closed && (i == 0 || i == w.Nodes.Length - 1))
                    throw new InvalidOperationException("Select an interior vertex.");
                var a = Node(i == 0 ? w.Nodes[^2] : w.Nodes[i - 1]).Position;
                var b = Node(w.Nodes[i + 1]).Position;
                if (Geometry.Length(a - b) < 1e-9)
                    throw new InvalidOperationException("This corner has no clear direction.");
                var p = Shape.Closest(n.Position, a, b);
                if (p == a || p == b)
                    throw new InvalidOperationException("This would collapse the corner.");
                Position(features, [p]);
                return;
            }
            if (command == ReshapeMode.Straighten)
            {
                Transform(Geometry.Straighten);
                return;
            }
        }
        foreach (var w in features)
        {
            if (
                w.Key.Type != Kind.Way
                || w.Nodes.Distinct().Count() != (w.Closed ? w.Nodes.Length - 1 : w.Nodes.Length)
            )
                throw new InvalidOperationException("Select simple ways.");
            var nodes = w.Nodes.Distinct().Select(Node).ToArray();
            if (nodes.Any(n => IsStaged(n.Key)))
                throw new InvalidOperationException("Reshape adjacent ways separately.");
            var points = nodes.Select(n => n.Position).ToArray();
            if (command == ReshapeMode.Square)
                Position(nodes, Geometry.Square(points, w.Closed));
            else if (command == ReshapeMode.Straighten && !w.Closed)
                Position(nodes, Geometry.Straighten(points));
            else if (command == ReshapeMode.Circularize && w.Closed)
                Circle(w, nodes, points);
            else
                throw new InvalidOperationException("Straighten an open line or circularize a closed way.");
        }
    }

    void Circle(Feature way, Feature[] nodes, Point[] points)
    {
        var center = new Point(points.Average(p => p.X), points.Average(p => p.Y));
        var radius = points.Average(p => Geometry.Length(p - center));
        var area = 0d;
        for (int i = 0; i < points.Length; i++)
        {
            var a = points[i] - center;
            var b = points[(i + 1) % points.Length] - center;
            area += a.X * b.Y - a.Y * b.X;
        }
        if (Math.Abs(area) < 1e-10)
            throw new InvalidOperationException("Select a ring with a nonzero area.");
        var angle = Geometry.Angle(points[0] - center);
        var divisions = (int)Math.Ceiling(20.0 / points.Length);
        var count = divisions * points.Length;
        var ids = new List<long>();
        for (int i = 0; i < count; i++)
        {
            var p = center + Geometry.Rotate(new(radius, 0), angle + Math.Sign(area) * i * Math.Tau / count);
            var node = i % divisions == 0 ? nodes[i / divisions] : NewNode(p);
            if (Mercator.Clamp(p) != p)
                throw new InvalidOperationException("Circle outside map.");
            Put(node with { Position = p });
            ids.Add(node.Key.Id);
        }
        ids.Add(ids[0]);
        if (divisions > 1)
            Put(way with { Nodes = [.. ids] });
    }

    static double Cross(Point a, Point b) => a.X * b.Y - a.Y * b.X;

    static double Dot(Point a, Point b) => a.X * b.X + a.Y * b.Y;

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
        var create = Keys.Count == 3 && Keys.All(k => k.Type == Kind.Node);
        var w = create ? NewWay(Keys.Select(k => k.Id).ToArray()) : SingleWay();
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
}

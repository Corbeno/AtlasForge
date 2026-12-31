using Avalonia;

namespace AtlasForge;

internal enum ReshapeMode
{
    Square,
    Straighten,
    Circularize,
}

// Stage the whole operation before changing the document or its spatial index.
internal sealed partial class FeatureEdit(Document doc, IReadOnlyList<Key> selection, bool preview = false)
{
    // Menu availability must not consume IDs or change document history.
    long temporary = long.MinValue;

    Feature NewNode(Point point)
    {
        if (!double.IsFinite(point.X + point.Y) || Mercator.Clamp(point) != point)
            throw new InvalidOperationException("Keep the geometry inside the map.");
        return preview ? new(Key.N(temporary++), 0, point, [], null) : doc.Node(point);
    }

    Feature NewWay(long[] ids) =>
        preview ? new(new(Kind.Way, temporary++), 0, default, ids, null) : doc.Way(ids, false);

    public bool HasChanges => updates.Count != 0 || removed.Count != 0;
    readonly Dictionary<Key, Feature> updates = new();
    readonly Dictionary<Key, Feature> removed = new();
    public IReadOnlyList<Key> Focus { get; private set; } = selection.ToArray();

    Feature Get(Key key) =>
        updates.GetValueOrDefault(key)
        ?? doc.Find(key)
        ?? throw new InvalidOperationException("Some of the geometry is missing.");

    Feature Node(long id) => Get(Key.N(id));

    Feature[] Selected() => selection.Select(Get).ToArray();

    Feature[] Ways(Key node) => doc.Users(node).Where(k => k.Type == Kind.Way).Select(Get).ToArray();

    void Independent(Feature f)
    {
        if (doc.Users(f.Key).Any(k => k.Type == Kind.Relation))
            throw new InvalidOperationException(
                "Remove this feature from its parent relations before changing its topology."
            );
    }

    void Put(Feature f) => updates[f.Key] = f;

    public void Apply(string? origin = null)
    {
        if (preview)
            throw new InvalidOperationException("A menu preview cannot be committed.");
        doc.CommitBatch(updates.Values, removed.Values, origin);
    }

    public Feature[] Nodes() =>
        Selected()
            .SelectMany(f => f.Key.Type == Kind.Node ? new[] { f } : f.Nodes.Select(Node))
            .DistinctBy(f => f.Key)
            .ToArray();

    public void Transform(Func<Point[], Point[]> transform)
    {
        var nodes = Nodes();
        Position(nodes, transform(nodes.Select(f => f.Position).ToArray()));
    }

    void Position(Feature[] nodes, Point[] positions)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            var p = positions[i];
            if (!double.IsFinite(p.X + p.Y) || Mercator.Clamp(p) != p)
                throw new InvalidOperationException("The edit would move a point outside the map.");
            if (Geometry.Length(nodes[i].Position - p) > 1e-8)
                Put(nodes[i] with { Position = p });
        }
    }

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
            if (nodes.Any(n => updates.ContainsKey(n.Key)))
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

    public void Paste(Feature[] source, Key[] roots, Point target)
    {
        var nodes = source.Where(f => f.Key.Type == Kind.Node).ToArray();
        var offset = target - Shape.Extent(nodes.Select(f => f.Position)).Center;
        var map = source.ToDictionary(f => f.Key, f => new Key(f.Key.Type, doc.Allocate()));
        foreach (var f in source)
        {
            var position = f.Key.Type == Kind.Node ? f.Position + offset : default;
            if (Mercator.Clamp(position) != position)
                throw new InvalidOperationException("Paste inside the map.");
            Put(
                f with
                {
                    Key = map[f.Key],
                    Version = 0,
                    Revision = null,
                    Position = position,
                    Tags = new Dictionary<string, string>(f.Tags),
                    Nodes = [.. f.Nodes.Select(id => map[Key.N(id)].Id)],
                }
            );
        }
        Focus = roots.Select(k => map[k]).ToArray();
    }
}

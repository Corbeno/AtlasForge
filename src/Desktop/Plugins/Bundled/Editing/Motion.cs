using Avalonia;

namespace AtlasForge;

// Keep the document and its snap targets fixed throughout a gesture.
internal sealed class Motion : IDisposable
{
    readonly Document document;
    readonly Feature[] nodes;
    readonly List<Shape> points = [];
    readonly List<MultipartShape> relations = [];
    (Cell Cell, Mesh Mesh)? preview;
    readonly IDisposable hidden;
    public Dictionary<long, Point> Positions { get; } = [];
    public List<Shape> Ways { get; } = [];

    public Motion(Document doc, Feature[] nodes)
    {
        document = doc;
        this.nodes = nodes;
        var affected = new HashSet<Key>();
        foreach (var node in nodes)
        {
            affected.Add(node.Key);
            if (doc.Index.Shapes.TryGetValue(node.Key, out var point) && !point.HoverOnly)
                points.Add(point);
            foreach (var parent in doc.Users(node.Key))
            {
                if (!affected.Add(parent) || parent.Type != Kind.Way)
                    continue;
                if (doc.Index.Shapes.TryGetValue(parent, out var way))
                    Ways.Add(way);
                affected.UnionWith(doc.Users(parent));
            }
        }
        foreach (var key in affected)
            if (
                key.Type == Kind.Relation
                && doc.Index.RelationShapes.GetValueOrDefault(key) is MultipartShape area
            )
                relations.Add(area);
        hidden = doc.Index.HideShapes(affected);
    }

    public void Update(Func<Point, Point> transform)
    {
        foreach (var node in nodes)
        {
            var position = transform(node.Position);
            if (Positions.TryGetValue(node.Key.Id, out var previous) && previous == position)
                continue;
            Positions[node.Key.Id] = position;
            preview = null;
        }
    }

    // Build once per rendered position, even if several pointer events arrived before this frame.
    public (Cell Cell, Mesh Mesh)? Preview(Func<Cell, Shape[], Mesh> build)
    {
        if (preview != null || Positions.Count == 0)
            return preview;
        var shapes = new List<Shape>(points.Count + Ways.Count + relations.Count);
        foreach (var node in points)
        {
            var p = Positions[node.Data.Key.Id];
            shapes.Add(
                node with
                {
                    Data = node.Data with { Position = p },
                    Points = [p],
                    Box = new Rect(p, default(Size)),
                }
            );
        }
        foreach (var way in Ways)
        {
            var path = way.Points.ToBuilder();
            for (int i = 0; i < path.Count; i++)
                if (Positions.TryGetValue(way.Data.Nodes[i], out var p))
                    path[i] = p;
            var moved = path.MoveToImmutable();
            shapes.Add(way with { Points = moved, Box = Shape.Extent(moved) });
        }
        foreach (var area in relations)
        {
            var (rings, inverted, paths) = Osm.LoadedRelationGeometry(document, area.Data, Positions);
            if (rings.Length + paths.Length > 0)
                shapes.Add(
                    new MultipartShape(area.Data, rings, paths, inverted)
                    {
                        IsArea = area.IsArea,
                        AreaPriority = area.AreaPriority,
                    }
                );
        }
        if (shapes.Count == 0)
            return null;
        var cell = Cell.At(Positions[nodes[0].Key.Id]);
        return preview = (cell, build(cell, shapes.ToArray()));
    }

    public void Dispose() => hidden.Dispose();
}

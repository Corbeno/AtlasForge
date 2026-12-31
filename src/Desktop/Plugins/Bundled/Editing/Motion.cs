using Avalonia;

namespace AtlasForge;

/// <summary>Preview moving nodes and their connected features without changing the document or snap targets.</summary>
public sealed class Motion : IDisposable
{
    readonly Document document;
    readonly Feature[] nodes;
    readonly List<Shape> points = [];
    readonly List<MultipartShape> relations = [];
    (Cell Cell, Mesh Mesh)? preview;
    readonly IDisposable hidden;
    internal Dictionary<long, Point> Positions { get; } = [];
    internal List<Shape> Ways { get; } = [];

    readonly Action? restore;
    bool disposed;

    /// <summary>Current world coordinates of the moving nodes.</summary>
    public IEnumerable<Point> PreviewPoints => Positions.Values;

    internal Motion(Document doc, Feature[] nodes, Action? restore = null)
    {
        this.restore = restore;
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

    /// <summary>Project the original positions to their new locations.</summary>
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

    /// <summary>Build the preview mesh once per rendered position with the active map style.</summary>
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

    /// <summary>Restore the original shapes when the gesture ends.</summary>
    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        hidden.Dispose();
        restore?.Invoke();
    }
}

using Avalonia;

namespace AtlasForge;

// Keep the document and its snap targets fixed throughout a gesture.
internal sealed class Motion : IDisposable
{
    readonly Feature[] nodes;
    readonly IDisposable hidden;
    public Dictionary<long, Point> Positions { get; } = [];
    public List<Shape> Ways { get; } = [];

    public Motion(Document doc, Feature[] nodes)
    {
        this.nodes = nodes;
        var affected = new HashSet<Key>();
        foreach (var node in nodes)
        {
            affected.Add(node.Key);
            foreach (var parent in doc.Users(node.Key))
            {
                if (!affected.Add(parent) || parent.Type != Kind.Way)
                    continue;
                if (doc.Index.Shapes.TryGetValue(parent, out var way))
                    Ways.Add(way);
                affected.UnionWith(doc.Users(parent));
            }
        }
        hidden = doc.Index.HideShapes(affected);
    }

    public void Update(Func<Point, Point> transform)
    {
        foreach (var node in nodes)
            Positions[node.Key.Id] = transform(node.Position);
    }

    public void Dispose() => hidden.Dispose();
}

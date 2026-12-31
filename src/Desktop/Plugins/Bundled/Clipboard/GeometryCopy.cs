using Avalonia;

namespace AtlasForge;

// Keep immutable feature values, independent of subsequent edits and the source document's lifetime.
internal sealed class GeometryCopy
{
    readonly Key[] roots;
    readonly Feature[] features;
    internal Point Center { get; }

    GeometryCopy(Key[] roots, Feature[] features)
    {
        this.roots = roots;
        this.features = features;
        Center = Shape.Extent(features.Where(f => f.Key.Type == Kind.Node).Select(n => n.Position)).Center;
    }

    internal static GeometryCopy Capture(Document doc, IReadOnlyList<Key> keys)
    {
        var source = new Dictionary<Key, Feature>();
        Feature Read(Key key) =>
            doc.Find(key) ?? throw new InvalidOperationException("Some of the geometry is missing.");
        foreach (var key in keys)
        {
            if (key.Type == Kind.Relation)
                throw new InvalidOperationException("Select nodes or ways to copy.");
            var feature = Read(key);
            source[key] = feature;
            foreach (var id in feature.Nodes)
                source.TryAdd(Key.N(id), Read(Key.N(id)));
        }
        return new([.. keys], [.. source.Values]);
    }

    internal Key[] Paste(Document doc, Point target, string origin)
    {
        var delta = target - Center;
        foreach (var item in features)
        {
            if (item.Key.Type != Kind.Node)
                continue;
            var position = item.Position + delta;
            if (!double.IsFinite(position.X + position.Y) || Mercator.Clamp(position) != position)
                throw new InvalidOperationException("Paste inside the map.");
        }

        var map = features.ToDictionary(item => item.Key, item => new Key(item.Key.Type, doc.Allocate()));
        var updates = features.Select(item => new Feature(
            map[item.Key],
            0,
            item.Key.Type == Kind.Node ? item.Position + delta : default,
            []
        )
        {
            Tags = item.Tags,
            Nodes = [.. item.Nodes.Select(id => map[Key.N(id)].Id)],
        });
        doc.Commit(updates, origin: origin);
        return [.. roots.Select(key => map[key])];
    }
}

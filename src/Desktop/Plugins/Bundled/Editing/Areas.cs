namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    Key Multipolygon(List<Member> members, Dictionary<string, string> tags)
    {
        if (tags.ContainsKey("type"))
            throw new InvalidOperationException("Resolve the type tag before creating a multipolygon.");
        tags["type"] = "multipolygon";
        var key = new Key(Kind.Relation, preview ? temporary++ : doc.Allocate());
        Put(new(key, 0, default, [], tags, members.ToArray()));
        return key;
    }

    // Preserve the existing multipolygon workflow for separate outlines and courtyards.
    Feature? TryUnion(
        List<Feature> ways,
        HashSet<Key> selectedWays,
        HashSet<long> absorbed,
        Feature[] features,
        out string[] roles
    )
    {
        var shapes = ways.Select(w =>
                doc.Index.Shapes.GetValueOrDefault(w.Key)
                ?? throw new InvalidOperationException("Some of the geometry is missing.")
            )
            .ToArray();
        if (shapes.Any(s => s.Points.Length < 4))
            throw new InvalidOperationException("Select valid area boundaries.");
        var points = shapes[0].Points.ToArray();
        try
        {
            roles = Osm.MultipolygonRoles(shapes.Select(s => s.Points.ToArray()).ToArray());
            return null;
        }
        catch (InvalidOperationException)
        {
            // Touching or crossing boundaries need a geometric union.
            roles = [];
        }

        var tags = CombineTags(features);
        // Join tests candidates against the starting outline. Retry with the expanded boundary.
        var remaining = shapes.Skip(1).ToList();
        while (remaining.Count > 0)
        {
            var result = PolygonUnion.Join(points, remaining, out var joined);
            if (result == null || joined.Count == 0)
                throw new InvalidOperationException("The selected areas must form one simple outline.");
            points = result;
            remaining.RemoveAll(s => joined.Contains(s.Data.Key));
        }

        var vertices = ways.SelectMany(w => w.Nodes).Distinct().Select(Node).ToArray();
        bool Protected(Feature n) =>
            !absorbed.Contains(n.Key.Id)
            && (n.Tags.Count != 0 || doc.Users(n.Key).Any(k => !selectedWays.Contains(k)));
        var existing = vertices
            .OrderByDescending(Protected)
            .DistinctBy(n => n.Position)
            .ToDictionary(n => n.Position);
        var boundary = new List<long>();
        var anchors = existing.Values.Where(Protected).ToArray();
        for (var i = 0; i < points.Length; i++)
        {
            var a = points[i];
            var b = points[(i + 1) % points.Length];
            if (!existing.TryGetValue(a, out var vertex))
            {
                vertex = NewNode(a);
                Put(vertex);
            }
            boundary.Add(vertex.Key.Id);
            // The building simplifier drops collinear points. Retain entrances and shared junctions.
            foreach (
                var n in anchors
                    .Where(n =>
                        n.Position != a
                        && n.Position != b
                        && (Shape.Closest(n.Position, a, b) - n.Position).ToVector().Length < 1e-8
                    )
                    .OrderBy(n => (n.Position - a).ToVector().Length)
            )
                boundary.Add(n.Key.Id);
        }
        var outline = Valid(ways[0], boundary);
        var retained = outline.ToHashSet();
        foreach (var n in vertices)
            if (!retained.Contains(n.Key.Id) && !Protected(n))
                removed[n.Key] = n;
        return ways[0] with { Nodes = [.. outline], Tags = tags };
    }

    void CombineAreas(List<Feature> ways, Feature[] nodes, string[] roles)
    {
        var members = new List<Member>();
        var tags = CombineTags(ways.Where((_, i) => roles[i] == "outer").Concat(nodes));
        for (int i = 0; i < ways.Count; i++)
        {
            members.Add(new(ways[i].Key, roles[i]));
            if (roles[i] == "outer")
                Put(ways[i] with { Tags = new Dictionary<string, string>() });
        }
        Focus = [Multipolygon(members, tags)];
    }
}

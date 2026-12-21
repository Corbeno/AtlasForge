namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    void Multipolygon(List<Member> members, Dictionary<string, string> tags)
    {
        if (tags.ContainsKey("type"))
            throw new InvalidOperationException("Resolve the type tag before creating a multipolygon.");
        tags["type"] = "multipolygon";
        var key = new Key(Kind.Relation, preview ? temporary++ : doc.Allocate());
        Put(new(key, 0, default, [], tags, members.ToArray()));
    }

    // Only unambiguous, separate boundaries can be grouped without a polygon union.
    void CombineAreas(List<Feature> ways)
    {
        var rings = ways.Select(w => w.Nodes.Select(id => Node(id).Position).ToArray()).ToArray();
        var roles = Osm.MultipolygonRoles(rings);
        var members = new List<Member>();
        var tags = Osm.MergeTags(ways.Where((_, i) => roles[i] == "outer"));
        for (int i = 0; i < ways.Count; i++)
        {
            members.Add(new(ways[i].Key, roles[i]));
            if (roles[i] == "outer")
                Put(ways[i] with { Tags = new Dictionary<string, string>() });
        }
        Multipolygon(members, tags);
    }
}

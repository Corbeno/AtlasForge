using Avalonia;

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
        var bounds = rings.Select(r => Shape.Extent(r)).ToArray();
        var depth = new int[rings.Length];
        for (int i = 0; i < rings.Length; i++)
        for (int j = 0; j < i; j++)
        {
            if (!bounds[i].Inflate(1e-8).Intersects(bounds[j]))
                continue;
            var a = rings[i];
            var b = rings[j];
            for (int k = 1; k < a.Length; k++)
            for (int l = 1; l < b.Length; l++)
                if (Crosses(a[k - 1], a[k], b[l - 1], b[l]))
                    throw new InvalidOperationException(
                        "Select separate or nested areas whose boundaries do not touch."
                    );
            if (Inside(a[0], b))
                depth[i]++;
            if (Inside(b[0], a))
                depth[j]++;
        }
        var members = new List<Member>();
        var tags = MergeTags(ways.Where((_, i) => depth[i] % 2 == 0));
        for (int i = 0; i < ways.Count; i++)
        {
            var inner = depth[i] % 2 == 1;
            members.Add(new(ways[i].Key, inner ? "inner" : "outer"));
            if (!inner)
                Put(ways[i] with { Tags = new Dictionary<string, string>() });
        }
        Multipolygon(members, tags);
    }

    static bool Crosses(Point a, Point b, Point c, Point d)
    {
        static double Side(Point x, Point y, Point z) =>
            (y.X - x.X) * (z.Y - x.Y) - (y.Y - x.Y) * (z.X - x.X);
        return new Rect(a, b).Normalize().Inflate(1e-8).Intersects(new Rect(c, d).Normalize().Inflate(1e-8))
            && Side(a, b, c) * Side(a, b, d) <= 0
            && Side(c, d, a) * Side(c, d, b) <= 0;
    }

    internal static bool Inside(Point p, ReadOnlySpan<Point> ring)
    {
        bool inside = false;
        for (int i = 1; i < ring.Length; i++)
        {
            var a = ring[i - 1];
            var b = ring[i];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                inside = !inside;
        }
        return inside;
    }
}

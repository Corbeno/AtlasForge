using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using Point = Avalonia.Point;

namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Visit the loaded nodes and ways of a selection, expanding nested relations once per key.</summary>
    public static IEnumerable<Feature> Parts(Document doc, IEnumerable<Key> selection)
    {
        var seen = new HashSet<Key>();
        var pending = new Stack<Key>(selection.Reverse());
        while (pending.TryPop(out var key))
        {
            if (!seen.Add(key) || doc.Find(key) is not { } item)
                continue;
            if (key.Type == Kind.Relation)
            {
                for (var i = item.Members.Length - 1; i >= 0; i--)
                    pending.Push(item.Members[i].Ref);
            }
            else
                yield return item;
        }
    }

    /// <summary>Stitch projected rings by node ID, independent of member direction or order.
    /// Returns no rings for incomplete or inconsistent boundaries. Use even-odd filling.</summary>
    public static Point[][] RelationRings(Document doc, Feature relation) =>
        RelationRings(doc.Items, relation);

    /// <summary>Stitch boundary rings from objects indexed by key.</summary>
    public static Point[][] RelationRings(IReadOnlyDictionary<Key, Feature> items, Feature relation)
    {
        if (relation.Get("type") is not ("multipolygon" or "boundary"))
            return [];
        var rings = new List<(Point[] Points, string Role)>();
        var chains = new Dictionary<long, List<Feature>>();
        var remaining = new Dictionary<Key, string>();
        foreach (var member in relation.Members)
        {
            if (member.Ref.Type != Kind.Way || member.Role is not ("outer" or "inner" or ""))
            {
                if (relation.Get("type") == "boundary")
                    continue;
                return [];
            }
            if (
                items.GetValueOrDefault(member.Ref) is not { } way
                || way.Nodes.Length < 2
                || !remaining.TryAdd(member.Ref, member.Role)
            )
                return [];
            if (way.Closed)
                continue;
            foreach (var id in new[] { way.Nodes[0], way.Nodes[^1] })
            {
                if (!chains.TryGetValue(id, out var list))
                    chains[id] = list = [];
                list.Add(way);
            }
        }
        foreach (var member in relation.Members)
        {
            if (!remaining.Remove(member.Ref, out var role))
                continue;
            var ids = items[member.Ref].Nodes.ToList();
            while (ids[0] != ids[^1])
            {
                var ends = chains[ids[^1]];
                if (ends.Count != 2 || ends.FirstOrDefault(w => remaining.ContainsKey(w.Key)) is not { } next)
                    return [];
                var nextRole = remaining[next.Key];
                remaining.Remove(next.Key);
                if (role == "")
                    role = nextRole;
                if (nextRole != "" && role != nextRole)
                    return [];
                if (next.Nodes[0] == ids[^1])
                    ids.AddRange(next.Nodes[1..]);
                else
                    ids.AddRange(next.Nodes.Reverse().Skip(1));
            }
            if (ids.Count < 4 || ids.Any(id => !items.ContainsKey(Key.N(id))))
                return [];
            var points = ids.Select(id => items[Key.N(id)].Position).ToArray();
            rings.Add((points, role));
        }
        var outlines = rings.Select(r => r.Points).ToArray();
        var roles = RingRoles(outlines);
        if (roles == null || rings.Where((r, i) => r.Role != "" && r.Role != roles[i]).Any())
            return [];
        return outlines;
    }

    // Use a spatial index so disjoint islands do not require pairwise topology tests.
    static string[]? RingRoles(IReadOnlyList<Point[]> rings)
    {
        var index = new STRtree<Polygon>();
        var polygons = new List<Polygon>();
        foreach (var points in rings)
        {
            var polygon = new Polygon(new LinearRing(points.Select(p => new Coordinate(p.X, p.Y)).ToArray()));
            if (!polygon.IsValid)
                return null;
            polygons.Add(polygon);
            index.Insert(polygon.EnvelopeInternal, polygon);
        }
        var roles = new List<string>();
        foreach (var polygon in polygons)
        {
            var depth = 0;
            foreach (var other in index.Query(polygon.EnvelopeInternal))
            {
                if (ReferenceEquals(other, polygon))
                    continue;
                var matrix = other.Relate(polygon);
                var contact = matrix.Get(Location.Boundary, Location.Boundary);
                if (contact == Dimension.Curve)
                    return null;
                if (matrix.IsContains())
                    depth++;
                else if (
                    !matrix.IsWithin()
                    && matrix.Get(Location.Interior, Location.Interior) == Dimension.Surface
                )
                    return null;
            }
            roles.Add(depth % 2 == 0 ? "outer" : "inner");
        }
        return roles.ToArray();
    }
}

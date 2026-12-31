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
    public static Point[][] RelationRings(IReadOnlyDictionary<Key, Feature> items, Feature relation) =>
        Stitch(items, relation, preview: false).Rings;

    /// <summary>Get closed rings and contiguous open paths for display during a partial download.
    /// When Inverted is true, shade outside the top-level rings. Paths face the estimated area on their right in screen coordinates.
    /// Optional positions override projected node coordinates by ID without mutating the document.
    /// Use RelationRings for validation and edits that require complete geometry.</summary>
    public static (Point[][] Rings, bool Inverted, Point[][] Paths) LoadedRelationGeometry(
        Document doc,
        Feature relation,
        IReadOnlyDictionary<long, Point>? positions = null
    ) => Stitch(doc.Items, relation, preview: true, positions);

    // Estimate winding with the endpoint chord, but never draw or pick that chord.
    // Positive cross products face right in screen coordinates. Straight fragments
    // retain member direction until a bend or the completed ring resolves the side.
    static void OrientPath(Point[] points, string role)
    {
        double area = 0;
        for (int i = 2; i < points.Length; i++)
        {
            var a = points[i - 1] - points[0];
            var b = points[i] - points[0];
            area += a.X * b.Y - a.Y * b.X;
        }
        if ((area < 0) != (role == "inner"))
            Array.Reverse(points);
    }

    static (Point[][] Rings, bool Inverted, Point[][] Paths) Stitch(
        IReadOnlyDictionary<Key, Feature> items,
        Feature relation,
        bool preview,
        IReadOnlyDictionary<long, Point>? positions = null
    )
    {
        var type = relation.Get("type");
        if (type is not ("multipolygon" or "boundary"))
            return ([], false, []);
        bool allowGaps = preview && type == "multipolygon" && relation.Get("area") != "no";
        var parts = new List<(ReadOnlyMemory<long> Nodes, string Role)>();
        var seen = new HashSet<Key>();
        bool missing = false;
        foreach (var member in relation.Members)
        {
            if (member.Ref.Type != Kind.Way || member.Role is not ("outer" or "inner" or ""))
            {
                if (type == "boundary")
                    continue;
                return ([], false, []);
            }
            if (!seen.Add(member.Ref))
                return ([], false, []);
            if (!items.TryGetValue(member.Ref, out var way))
            {
                if (!allowGaps)
                    return ([], false, []);
                missing = true;
                continue;
            }
            if (way.Nodes.Length < 2)
                return ([], false, []);

            // Split at missing nodes. Runs still join adjacent ways by node ID.
            var nodes = way.Nodes.AsMemory();
            int start = 0;
            for (int i = 0; i < nodes.Length; i++)
            {
                if (items.ContainsKey(Key.N(nodes.Span[i])))
                    continue;
                if (!allowGaps)
                    return ([], false, []);
                missing = true;
                if (i - start >= 2)
                    parts.Add((nodes[start..i], member.Role));
                start = i + 1;
            }
            if (nodes.Length - start >= 2)
                parts.Add((nodes[start..], member.Role));
        }

        var rings = new List<(Point[] Points, string Role)>();
        var paths = new List<Point[]>();
        if (!JoinParts(items, parts, missing, rings, paths, positions))
            return ([], false, []);

        var outlines = rings.Select(r => r.Points).ToArray();
        var roles = RingRoles(outlines);
        if (roles == null)
            return ([], false, []);
        // A missing enclosing shell flips the parity of every known role.
        bool? inverted = null;
        for (int i = 0; i < rings.Count; i++)
        {
            if (rings[i].Role == "")
                continue;
            var mismatch = rings[i].Role != roles[i];
            if ((!missing && mismatch) || (inverted.HasValue && inverted.Value != mismatch))
                return ([], false, []);
            inverted = mismatch;
        }
        return (outlines, inverted == true, paths.ToArray());
    }

    static bool JoinParts(
        IReadOnlyDictionary<Key, Feature> items,
        List<(ReadOnlyMemory<long> Nodes, string Role)> parts,
        bool missing,
        List<(Point[] Points, string Role)> rings,
        List<Point[]> paths,
        IReadOnlyDictionary<long, Point>? positions
    )
    {
        Point Position(long id) =>
            positions != null && positions.TryGetValue(id, out var p) ? p : items[Key.N(id)].Position;
        var ends = new Dictionary<long, List<int>>();
        void Link(long id, int index)
        {
            if (!ends.TryGetValue(id, out var list))
                ends[id] = list = [];
            list.Add(index);
        }
        for (int i = 0; i < parts.Count; i++)
        {
            var nodes = parts[i].Nodes.Span;
            if (nodes[0] == nodes[^1])
                continue;
            Link(nodes[0], i);
            Link(nodes[^1], i);
        }

        // Start open paths at a loose end so each chain requires one forward walk.
        var used = new bool[parts.Count];
        foreach (var (id, adjacent) in ends)
        {
            if (adjacent.Count > 2)
                return false;
            if (adjacent.Count == 1 && !used[adjacent[0]] && (!missing || !Walk(adjacent[0], id)))
                return false;
        }
        for (int i = 0; i < parts.Count; i++)
            if (!used[i] && !Walk(i, parts[i].Nodes.Span[0]))
                return false;
        return true;

        bool Walk(int index, long first)
        {
            var initial = parts[index];
            if (initial.Nodes.Span[0] == initial.Nodes.Span[^1])
            {
                if (initial.Nodes.Length < 4)
                    return false;
                used[index] = true;
                var ring = new Point[initial.Nodes.Length];
                for (int i = 0; i < ring.Length; i++)
                    ring[i] = Position(initial.Nodes.Span[i]);
                rings.Add((ring, initial.Role));
                return true;
            }
            var points = new List<Point>(initial.Nodes.Length) { Position(first) };
            var role = "";
            long current = first;
            while (!used[index])
            {
                used[index] = true;
                var part = parts[index];
                if (role == "")
                    role = part.Role;
                if (part.Role != "" && role != part.Role)
                    return false;
                var nodes = part.Nodes.Span;
                bool forward = nodes[0] == current;
                for (int i = 1; i < nodes.Length; i++)
                {
                    current = forward ? nodes[i] : nodes[^(i + 1)];
                    points.Add(Position(current));
                }
                if (current == first)
                {
                    if (points.Count < 4)
                        return false;
                    rings.Add((points.ToArray(), role));
                    return true;
                }
                var next = ends[current];
                if (next.Count == 1)
                {
                    var path = points.ToArray();
                    OrientPath(path, role);
                    paths.Add(path);
                    return true;
                }
                if (next.Count != 2)
                    return false;
                index = next[0] == index ? next[1] : next[0];
            }
            return false;
        }
    }

    // Use a spatial index so disjoint islands do not require pairwise topology tests.
    static string[]? RingRoles(IReadOnlyList<Point[]> rings)
    {
        if (rings.Count == 0)
            return [];
        var index = new STRtree<int>();
        var polygons = new Polygon[rings.Count];
        for (int i = 0; i < rings.Count; i++)
        {
            var polygon = new Polygon(
                new LinearRing(Array.ConvertAll(rings[i], p => new Coordinate(p.X, p.Y)))
            );
            if (!polygon.IsValid)
                return null;
            if (rings.Count == 1)
                return ["outer"];
            polygons[i] = polygon;
            index.Insert(polygon.EnvelopeInternal, i);
        }
        // One relationship matrix answers both containment directions.
        var depths = new int[rings.Count];
        for (int i = 0; i < polygons.Length; i++)
        {
            foreach (var j in index.Query(polygons[i].EnvelopeInternal))
            {
                if (j <= i)
                    continue;
                var matrix = polygons[i].Relate(polygons[j]);
                var contact = matrix.Get(Location.Boundary, Location.Boundary);
                if (contact == Dimension.Curve)
                    return null;
                if (matrix.IsContains())
                    depths[j]++;
                else if (matrix.IsWithin())
                    depths[i]++;
                else if (matrix.Get(Location.Interior, Location.Interior) == Dimension.Surface)
                    return null;
            }
        }
        return Array.ConvertAll(depths, depth => depth % 2 == 0 ? "outer" : "inner");
    }
}

using Avalonia;
using NetTopologySuite.Geometries;
using NetTopologySuite.Index.Strtree;
using Point = Avalonia.Point;

namespace AtlasForge;

internal sealed partial class OsmValidator
{
    // iD crossing_ways, almost_junction, close_nodes and unsquare_way (ISC).
    enum LineType
    {
        Other,
        Road,
        Water,
        Rail,
        Building,
        Air,
    }

    static LineType Type(Feature f)
    {
        if (f.Get("aeroway") is "runway" or "taxiway")
            return LineType.Air;
        if (f.Get("building") is not ("" or "no" or "demolished" or "dismantled" or "proposed" or "razed"))
            return LineType.Building;
        if (Road(f))
            return LineType.Road;
        if (Osm.IsArea(f))
            return LineType.Other;
        if (Water(f))
            return LineType.Water;
        if (
            f.Get("railway")
            is "rail"
                or "light_rail"
                or "tram"
                or "subway"
                or "monorail"
                or "funicular"
                or "miniature"
                or "narrow_gauge"
                or "disused"
                or "preserved"
        )
            return LineType.Rail;
        return LineType.Other;
    }

    Feature Tagged(Feature way) =>
        Type(way) != LineType.Other
            ? way
            : Parents(way.Key)
                .FirstOrDefault(r => r.Get("type") == "multipolygon" && Type(r) != LineType.Other)
                ?? way;

    static string Level(Feature f, string key) => f.Tags.GetValueOrDefault(key, "0");

    static bool SameGrade(Feature a, Feature b, bool extension)
    {
        if (Level(a, "level") != Level(b, "level") || Level(a, "layer") != Level(b, "layer"))
            return false;
        if (!extension && a.Get("layer") != "" && a.Get("layer") == b.Get("layer"))
            return true;
        return Has(a, "bridge") == Has(b, "bridge") && Has(a, "tunnel") == Has(b, "tunnel");
    }

    static bool IceOrPier(Feature f) =>
        f.Get("man_made") == "pier" || f.Get("ice_road") == "yes" || f.Get("surface") == "ice";

    // Return the fraction along AB. Parallel segments do not form a crossing.
    static double Intersection(Point a, Point b, Point c, Point d)
    {
        var ab = b - a;
        var cd = d - c;
        var ac = c - a;
        var det = ab.X * cd.Y - ab.Y * cd.X;
        if (det == 0)
            return double.NaN;
        var u = (ac.X * ab.Y - ac.Y * ab.X) / det;
        if (u is < 0 or > 1)
            return double.NaN;
        return (ac.X * cd.Y - ac.Y * cd.X) / det;
    }

    // The document indexes whole shapes. Cache a second level for long ways only,
    // so nearby winding roads do not compare every pair of segments.
    readonly Dictionary<Key, STRtree<int>> segments = [];

    IEnumerable<int> Candidates(Shape shape, Rect bounds)
    {
        var points = shape.Points;
        if (points.Length <= 64)
            return Enumerable.Range(1, points.Length - 1);
        if (!segments.TryGetValue(shape.Data.Key, out var tree))
        {
            tree = new();
            for (int i = 1; i < points.Length; i++)
            {
                var a = points[i - 1];
                var b = points[i];
                tree.Insert(new Envelope(a.X, b.X, a.Y, b.Y), i);
            }
            segments.Add(shape.Data.Key, tree);
        }
        return tree.Query(new Envelope(bounds.Left, bounds.Right, bounds.Top, bounds.Bottom));
    }

    IEnumerable<OsmIssue> Crossings(Shape shape)
    {
        var way = shape.Data;
        var tagged = Tagged(way);
        var type = Type(tagged);
        if (type == LineType.Other)
            yield break;
        HashSet<Key>? reported = null;
        for (int i = 1; i < shape.Points.Length; i++)
        {
            var a = shape.Points[i - 1];
            var b = shape.Points[i];
            var bounds = new Rect(a, b).Normalize();
            foreach (var other in doc.Index.Intersecting(bounds))
            {
                var f = other.Data;
                if (f.Key.Type != Kind.Way || f.Key.Id <= way.Key.Id || reported?.Contains(f.Key) == true)
                    continue;
                var target = Tagged(f);
                var kind = Type(target);
                if (
                    kind == LineType.Other
                    || target.Key == tagged.Key
                    || !SameGrade(tagged, target, false)
                    || type == LineType.Water && IceOrPier(target)
                    || kind == LineType.Water && IceOrPier(tagged)
                )
                    continue;
                foreach (var j in Candidates(other, bounds))
                {
                    var c = f.Nodes[j - 1];
                    var d = f.Nodes[j];
                    if (
                        c == way.Nodes[i - 1]
                        || c == way.Nodes[i]
                        || d == way.Nodes[i - 1]
                        || d == way.Nodes[i]
                    )
                        continue;
                    var fraction = Intersection(a, b, other.Points[j - 1], other.Points[j]);
                    if (!(fraction is >= 0 and <= 1))
                        continue;
                    if (
                        type == LineType.Building
                        && kind == LineType.Building
                        && (
                            fraction is 0 or 1
                            || Intersection(other.Points[j - 1], other.Points[j], a, b) is 0 or 1
                        )
                    )
                        continue;
                    (reported ??= []).Add(f.Key);
                    yield return new(
                        way.Key,
                        "Crossing ways",
                        $"Crosses {f.Key} without a shared node. Check the connection or vertical separation.",
                        false
                    );
                    break;
                }
            }
        }
    }

    Key? AlmostJunction(Shape way, Feature tip, bool first)
    {
        if (
            !Road(way.Data)
            || Entrance(tip)
            || tip.Get("noexit") == "yes"
            || Parents(tip.Key).Count(f => f.Key.Type == Kind.Way) != 1
        )
            return null;
        var a = tip.Position;
        var delta = a - (first ? way.Points[1] : way.Points[^2]);
        var length = delta.ToVector().Length;
        if (length == 0)
            return null;
        var b = a + delta * (5 / Mercator.Meters(a) / length);
        var closest = double.PositiveInfinity;
        Key? result = null;
        var bounds = new Rect(a, b).Normalize();
        foreach (var other in doc.Index.Intersecting(bounds))
        {
            var f = other.Data;
            if (f.Key.Type != Kind.Way || !Road(f) || !SameGrade(way.Data, f, true))
                continue;
            foreach (var j in Candidates(other, bounds))
            {
                if (f.Nodes[j - 1] == tip.Key.Id || f.Nodes[j] == tip.Key.Id)
                    continue;
                var t = Intersection(a, b, other.Points[j - 1], other.Points[j]);
                if (t is > 0 and <= 1 && t < closest)
                {
                    closest = t;
                    result = f.Key;
                }
            }
        }
        return result;
    }

    static readonly string[] VerticalKeys = ["layer", "level", "addr:housenumber", "addr:unit", "addr:floor"];

    IEnumerable<OsmIssue> Detached(Feature node)
    {
        var radius = 0.2 / Mercator.Meters(node.Position);
        foreach (var shape in doc.Index.Intersecting(new Rect(node.Position, default(Size)).Inflate(radius)))
        {
            var other = shape.Data;
            if (
                other.Key.Type != Kind.Node
                || other.Key.Id <= node.Key.Id
                || shape.WayUses != 0
                || (other.Position - node.Position).ToVector().Length >= radius
            )
                continue;
            if (
                VerticalKeys.Any(k => Level(node, k) != Level(other, k))
                || node.Get("memorial") == "stolperstein" && other.Get("memorial") == "stolperstein"
                || node.Get("memorial:type") == "stolperstein" && other.Get("memorial:type") == "stolperstein"
            )
                continue;
            yield return new(
                node.Key,
                "Close points",
                $"Within 20 cm of {other.Key}. Check for duplicates or different levels.",
                false
            );
        }
    }

    bool Unsquare(Shape shape)
    {
        var way = shape.Data;
        if (
            !shape.IsArea
            || !Has(way, "building")
            || way.Get("nonsquare") == "yes"
            || way.Nodes.Length is < 5 or > 11
        )
            return false;
        bool skew = false;
        var p = shape.Points;
        for (int i = 0; i < p.Length - 1; i++)
        {
            var a = p[i == 0 ? p.Length - 2 : i - 1] - p[i];
            var b = p[i + 1] - p[i];
            var norm = a.ToVector().Length * b.ToVector().Length;
            if (norm == 0)
                return false;
            var dot = Math.Abs((a.X * b.X + a.Y * b.Y) / norm);
            if (dot > Math.Sin(5 * Math.PI / 180) && dot < Math.Cos(5 * Math.PI / 180))
                return false;
            if (dot > 0.05 && dot < 0.99)
                skew = true;
        }
        return skew
            && way.Nodes.All(id =>
                Loaded(doc.Find(Key.N(id))!)
                && !Parents(Key.N(id)).Any(f => f.Key != way.Key && Has(Tagged(f), "building"))
            );
    }

    double Threshold(Shape shape)
    {
        var way = shape.Data;
        if (
            way.Nodes.Length <= 2
            || way.Closed && way.Nodes.Length <= 4
            || (shape.Box.BottomRight - shape.Box.TopLeft).ToVector().Length
                * Mercator.Meters(shape.Box.Center)
                < 1.5
            || Has(way, "boundary")
        )
            return 0;
        var distance =
            Has(way, "indoor") ? 0.01
            : Osm.IsBuilding(way) ? 0.05
            : Path(way) ? 0.1
            : 0.2;
        foreach (var r in Parents(way.Key))
        {
            if (r.Get("type") == "boundary")
                return 0;
            if (r.Get("type") == "multipolygon")
            {
                if (Has(r, "indoor"))
                    return 0.01;
                if (Osm.IsBuilding(r))
                    distance = Math.Min(distance, 0.05);
            }
        }
        return distance;
    }

    /// <summary>Check a loaded object, including its spatial neighbors and directional connections. Check both sides of a pair since only the lower ID reports it.</summary>
    public IEnumerable<OsmIssue> Validate(Feature f)
    {
        var referenced = doc.Users(f.Key).Any();
        if (f.Key.Type == Kind.Node && f.Tags.Count == 0 && !referenced && !Loaded(f))
            yield break;
        foreach (var issue in OsmValidator.Validate(f, doc.Items, referenced))
            yield return issue;
        if (f.Tags.Count > 0)
        {
            foreach (var issue in IdValidation.Attributes(f, referenced))
                yield return issue;
            if (
                presets != null
                && !(f.Key.Type == Kind.Node && Parents(f.Key).Any(w => w.Get("addr:interpolation") != ""))
            )
                foreach (var issue in presets.Validate(f, doc.Geometry(f)))
                    yield return issue;
        }
        if (!doc.Index.Shapes.TryGetValue(f.Key, out var shape))
            yield break;
        if (f.Key.Type == Kind.Node)
        {
            if (shape.WayUses == 0)
                foreach (var issue in Detached(f))
                    yield return issue;
            yield break;
        }
        foreach (var issue in Crossings(shape))
            yield return issue;
        if (Unsquare(shape))
            yield return new(
                f.Key,
                "Unsquare buildings",
                "Nearly square corners. Check the outline or tag nonsquare=yes if intentional.",
                false
            );
        var threshold = Threshold(shape);
        if (threshold > 0)
            for (int i = 1; i < f.Nodes.Length; i++)
            {
                var a = shape.Points[i - 1];
                var b = shape.Points[i];
                var distance = (a - b).ToVector().Length * Mercator.Meters(a);
                if (distance == 0 || distance > threshold)
                    continue;
                var one = doc.Find(Key.N(f.Nodes[i - 1]))!;
                var two = doc.Find(Key.N(f.Nodes[i]))!;
                if (one.Tags.Count > 0 && two.Tags.Count > 0)
                    continue;
                if (
                    Parents(one.Key)
                        .Any(p =>
                            p.Key != f.Key
                            && p.Nodes.Contains(two.Key.Id)
                            && doc.Index.Shapes.TryGetValue(p.Key, out var shared)
                            && Threshold(shared) < distance
                        )
                )
                    continue;
                yield return new(
                    f.Key,
                    "Close vertices",
                    $"Nodes {one.Key.Id} and {two.Key.Id} are unusually close together.",
                    false
                );
            }
        if (f.Closed || !Road(f) && !Water(f))
            yield break;
        foreach (var first in new[] { true, false })
        {
            var id = first ? f.Nodes[0] : f.Nodes[^1];
            var tip = doc.Find(Key.N(id))!;
            if (!Loaded(tip) || f.Nodes.Count(n => n == id) > 1)
                continue;
            if (AlmostJunction(shape, tip, first) is { } target)
                yield return new(
                    f.Key,
                    "Almost junctions",
                    $"Node {id} stops within 5 m of {target}. Check whether to connect them.",
                    false
                );
            if (Impossible(f, tip, first))
                yield return new(
                    f.Key,
                    "Impossible one-ways",
                    $"No {(first == (Direction(f) == 1) ? "entry to" : "exit from")} this one-way at node {id}. Check flow direction.",
                    false
                );
        }
    }
}

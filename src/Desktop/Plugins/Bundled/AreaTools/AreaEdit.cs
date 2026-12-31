using Avalonia;
using NetTopologySuite.Geometries;
using Point = Avalonia.Point;

namespace AtlasForge;

internal sealed class AreaEdit(Document document, IReadOnlyList<Key> keys) : SelectionEdit(document, keys)
{
    Polygon PolygonOf(Feature way) => PolygonOf(Path(way));

    static Polygon PolygonOf(Point[] path)
    {
        if (path.Length < 4 || path[0] != path[^1])
            throw new InvalidOperationException("Select a closed outline.");
        var polygon = new Polygon(new LinearRing(path.Select(p => new Coordinate(p.X, p.Y)).ToArray()));
        if (!polygon.IsValid)
            throw new InvalidOperationException("Repair the invalid outline first.");
        return polygon;
    }

    // Two vertices define a chord. Both results must lie within the source, even for a concave outline.
    public void SplitObject()
    {
        var nodes = Keys.Where(k => k.Type == Kind.Node).ToArray();
        if (nodes.Length != 2 || Keys.Count > 3)
            throw new InvalidOperationException("Select two nonadjacent vertices on the same outline.");
        var candidates = Ways(nodes[0]).Where(w => w.Closed && w.Nodes.Contains(nodes[1].Id)).ToArray();
        var target = Keys.FirstOrDefault(k => k.Type != Kind.Node);
        if (target.Type == Kind.Way)
            candidates = candidates.Where(w => w.Key == target).ToArray();
        if (target.Type == Kind.Relation)
            candidates = candidates.Where(w => Parents(w.Key).Contains(target)).ToArray();
        if (candidates.Length != 1)
            throw new InvalidOperationException("Choose one common outline with the two vertices.");
        var way = candidates[0];
        var parents = Parents(way.Key);
        Feature? group = null;
        if (parents.Length == 0)
        {
            if (!doc.IsArea(way))
                throw new InvalidOperationException("Select an area.");
        }
        else
        {
            group = Get(parents[0]);
            if (parents.Length != 1 || group.Get("type") != "multipolygon" || Parents(group.Key).Length != 0)
                throw new InvalidOperationException("Choose a single independent multipolygon.");
            group = Osm.InferMultipolygonRoles(doc, group)
                ?? throw new InvalidOperationException("Load complete closed rings.");
            if (
                group.Members.Count(m => m.Role == "outer") != 1
                || !group.Members.Any(m => m.Ref == way.Key && m.Role == "outer")
            )
                throw new InvalidOperationException("Choose two vertices on the single outer ring.");
        }
        var source = PolygonOf(way);
        var a = way.Nodes.IndexOf(nodes[0].Id);
        var b = way.Nodes.IndexOf(nodes[1].Id);
        if (a > b)
            (a, b) = (b, a);
        if (b - a < 2 || way.Nodes.Length - 1 - (b - a) < 2)
            throw new InvalidOperationException("Use nonadjacent vertices.");
        var first = way with { Nodes = [.. way.Nodes[a..(b + 1)], way.Nodes[a]] };
        var second = NewWay([.. way.Nodes[b..], .. way.Nodes[1..(a + 1)], way.Nodes[b]]) with
        {
            Tags = way.Tags,
        };
        var left = PolygonOf(first);
        var right = PolygonOf(second);
        if (!source.Covers(left) || !source.Covers(right) || left.Overlaps(right))
            throw new InvalidOperationException("The cut must stay inside the area.");
        Put(first);
        Put(second);
        Focus = [first.Key, second.Key];
        if (group == null)
            return;
        var one = new List<Member> { new(first.Key, "outer") };
        var two = new List<Member> { new(second.Key, "outer") };
        foreach (var hole in group.Members.Where(m => m.Role == "inner"))
        {
            var polygon = PolygonOf(Get(hole.Ref));
            if (left.Covers(polygon))
                one.Add(hole);
            else if (right.Covers(polygon))
                two.Add(hole);
            else
                throw new InvalidOperationException("The cut intersects a hole.");
        }
        var changed = group with { Members = [.. one] };
        var tags = new Dictionary<string, string>(group.Tags);
        tags.Remove("type");
        var other = Multipolygon(two, tags);
        ValidateParent(changed);
        ValidateParent(Get(other));
        Put(changed);
        Focus = [group.Key, other];
    }

    static (Polygon[] Polygons, bool Hole) Clip(Point[] target, Point[] mask, bool subtract)
    {
        var source = PolygonOf(target);
        var cutter = PolygonOf(mask);
        NetTopologySuite.Geometries.Geometry result;
        try
        {
            result = subtract ? source.Difference(cutter) : source.Intersection(cutter);
        }
        catch (TopologyException ex)
        {
            throw new InvalidOperationException("Repair the boundaries before clipping.", ex);
        }
        if (result.IsEmpty || result.Area == 0 || result.Area >= source.Area || !result.IsValid)
            throw new InvalidOperationException("The result must retain part of the target area.");
        var polygons = Enumerable
            .Range(0, result.NumGeometries)
            .Select(result.GetGeometryN)
            .OfType<Polygon>()
            .OrderByDescending(p => p.Area)
            .ToArray();
        if (polygons.Length == 0)
            throw new InvalidOperationException("No polygon remains.");
        return (polygons, subtract && source.Contains(cutter) && source.Boundary.Disjoint(cutter.Boundary));
    }

    public async Task OverlayAreaAsync(bool subtract, CancellationToken token)
    {
        if (Keys.Count != 2 || Keys.Any(k => k.Type != Kind.Way || !doc.IsArea(Get(k))))
            throw new InvalidOperationException("Select a target area first and a clipping area second.");
        var target = Get(Keys[0]);
        var mask = Get(Keys[1]);
        Independent(target);
        var revision = doc.Revision;
        var outline = Path(target);
        var boundary = Path(mask);
        var (polygons, hole) = await Task.Run(() => Clip(outline, boundary, subtract), token);
        token.ThrowIfCancellationRequested();
        if (doc.Revision != revision)
            throw new InvalidOperationException("The map changed while clipping. Try again.");
        if (hole)
        {
            Put(target with { Tags = Feature.Empty });
            var key = Multipolygon([new(target.Key, "outer"), new(mask.Key, "inner")], new(target.Tags));
            ValidateParent(Get(key));
            Focus = [key];
            return;
        }
        var vertices = target
            .Nodes.Concat(mask.Nodes)
            .Distinct()
            .Select(Node)
            .DistinctBy(n => n.Position)
            .ToDictionary(n => n.Position);
        var retained = new HashSet<long>();
        var members = new List<Member>();
        bool simple = polygons.Length == 1 && polygons[0].NumInteriorRings == 0;
        void Ring(LineString line, string role)
        {
            var ids = new List<long>();
            foreach (var c in line.Coordinates)
            {
                var p = new Point(c.X, c.Y);
                if (!vertices.TryGetValue(p, out var n))
                {
                    vertices[p] = n = NewNode(p);
                    Put(n);
                }
                ids.Add(n.Key.Id);
                retained.Add(n.Key.Id);
            }
            var way = members.Count == 0 ? target with { Nodes = [.. ids] } : NewWay(ids.ToArray());
            if (!simple)
                way = way with { Tags = Feature.Empty };
            Put(way);
            members.Add(new(way.Key, role));
        }
        foreach (var polygon in polygons)
        {
            Ring(polygon.ExteriorRing, "outer");
            for (int i = 0; i < polygon.NumInteriorRings; i++)
                Ring(polygon.GetInteriorRingN(i), "inner");
        }
        RetireVertices(target, retained);
        if (simple)
            Focus = [target.Key];
        else
        {
            var relation = Multipolygon(members, new(target.Tags));
            ValidateParent(Get(relation));
            Focus = [relation];
        }
    }

    public void UpdateMultipolygon()
    {
        var selected = Selected();
        var relations = selected.Where(f => f.Key.Type == Kind.Relation).ToArray();
        var ways = selected.Where(f => f.Key.Type == Kind.Way).ToArray();
        if (relations.Length == 0)
            relations = ways.SelectMany(w => Parents(w.Key))
                .Distinct()
                .Select(Get)
                .Where(f => f.Get("type") == "multipolygon")
                .ToArray();
        if (
            relations.Length != 1
            || relations[0].Get("type") != "multipolygon"
            || selected.Any(f => f.Key.Type == Kind.Node)
        )
            throw new InvalidOperationException("Select one multipolygon or one of its member ways.");
        var original = relations[0];
        var existing = original.Members.Select(m => m.Ref).ToHashSet();
        var additions = ways.Where(w => !existing.Contains(w.Key)).Select(w => new Member(w.Key, ""));
        var pending = original with { Members = original.Members.AddRange(additions) };
        var relation = Osm.InferMultipolygonRoles(doc, pending) ?? pending;
        ValidateParent(relation);
        var outers = relation.Members.Where(m => m.Role == "outer").Select(m => Get(m.Ref)).ToArray();
        var sources = outers
            .Where(w => w.Closed && Osm.IsArea(w) && w.Tags.Count > 0 && !w.Tags.ContainsKey("type"))
            .ToArray();
        if (sources.Length > 0)
        {
            var tags = Osm.MergeTags(sources.Append(relation));
            foreach (var w in sources)
            {
                if (Parents(w.Key).Any(k => k != original.Key))
                    throw new InvalidOperationException("A tagged outer belongs to another relation.");
                Put(w with { Tags = Feature.Empty });
            }
            relation = relation with { Tags = tags };
        }
        if (!original.Members.SequenceEqual(relation.Members) || sources.Length > 0)
            Put(relation);
        Focus = [original.Key];
    }
}

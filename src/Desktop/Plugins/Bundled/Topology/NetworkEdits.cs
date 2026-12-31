using Avalonia;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Index.Strtree;
using Coordinate = NetTopologySuite.Geometries.Coordinate;
using Envelope = NetTopologySuite.Geometries.Envelope;

namespace AtlasForge;

internal sealed partial class TopologyEdit
{
    internal double Radius { get; init; }

    internal static SnapTarget? Segment(Document document, Feature node, double radius, Key? way = null)
    {
        var point = node.Position;
        IEnumerable<Shape> candidates = way is { } key
            ? document.Index.Shapes.TryGetValue(key, out var target)
                ? [target]
                : []
            : document.Index.Intersecting(new Rect(point, default(Size)).Inflate(radius));
        var best = double.PositiveInfinity;
        SnapTarget? hit = null;
        foreach (var shape in candidates)
        {
            if (shape.Data.Key.Type != Kind.Way || shape.Data.Nodes.Contains(node.Key.Id))
                continue;
            var (i, q, d) = Nearest(shape.Points, point);
            if (
                i == 0
                || d >= best
                || way == null && d > radius
                || q == shape.Points[i - 1]
                || q == shape.Points[i]
            )
                continue;
            hit = new(shape, q, i);
            best = d;
        }
        return hit;
    }

    public void Connect(bool move, double radius)
    {
        var nodes = Selected().Where(f => f.Key.Type == Kind.Node).ToArray();
        var ways = Keys.Where(k => k.Type == Kind.Way).ToArray();
        if (nodes.Length == 0 || ways.Length > 1)
            throw new InvalidOperationException("Select nodes and optionally one target way.");
        var hits = new List<(Feature Node, SnapTarget Hit)>();
        foreach (var node in nodes)
        {
            var hit = Segment(doc, node, radius, ways.Length == 1 ? ways[0] : null);
            if (hit == null)
                throw new InvalidOperationException("Select a nearby segment or merge with its endpoint.");
            if (move)
                Position([node], [hit.Position]);
            hits.Add((node, hit));
        }
        if (move)
            foreach (var parent in ParentWays(nodes))
                CheckPath(Path(parent), parent.Closed);
        foreach (var way in SnapTarget.InsertDraft(hits))
        {
            CheckPath(Path(way), way.Closed);
            Put(way);
        }
    }

    public void Detach()
    {
        var features = Selected();
        var nodes = features.Where(f => f.Key.Type == Kind.Node).ToArray();
        var ways = features.Where(f => f.Key.Type == Kind.Way).ToArray();
        var ids = nodes.Select(n => n.Key.Id).ToHashSet();
        var targets = Targets(nodes, ways);
        if (ways.Length == 0 && nodes.Any(n => doc.IsJunction(n.Key)))
            throw new InvalidOperationException("Also select the way to disconnect from this shared node.");
        foreach (var w in targets)
        {
            if (!w.Nodes.Any(ids.Contains))
                continue;
            Independent(w);
            var changed = w with { Nodes = [.. Valid(w, w.Nodes.Where(id => !ids.Contains(id)))] };
            CheckPath(Path(changed), changed.Closed);
            Put(changed);
        }
        Focus = nodes.Select(n => n.Key).ToArray();
    }

    internal int IntersectionCount { get; private set; }

    readonly record struct Crossing(Point Position, long? NodeId);

    public async Task IntersectionsAsync(CancellationToken token)
    {
        var ways = Selected();
        if (ways.Length < 2 || ways.Any(w => w.Key.Type != Kind.Way))
            throw new InvalidOperationException("Select two or more ways.");
        if (ways.Any(w => w.Nodes.Length < 2))
            throw new InvalidOperationException("Choose complete ways.");
        var paths = ways.Select(Path).ToArray();
        var revision = doc.Revision;
        var cuts = await Task.Run(() => FindCrossings(ways, paths, token), token);
        token.ThrowIfCancellationRequested();
        if (doc.Revision != revision)
            throw new InvalidOperationException("The map changed while finding intersections. Try again.");
        var used = new Dictionary<Crossing, Key>();
        for (int w = 0; w < ways.Length; w++)
        {
            var ids = new List<long> { ways[w].Nodes[0] };
            for (int i = 1; i < paths[w].Length; i++)
            {
                if (cuts.TryGetValue((w, i), out var set))
                    foreach (var hit in set)
                    {
                        if (!used.TryGetValue(hit, out var key))
                        {
                            if (hit.NodeId is { } existing)
                                key = Key.N(existing);
                            else
                            {
                                var node = NewNode(hit.Position);
                                Put(node);
                                key = node.Key;
                            }
                            used.Add(hit, key);
                        }
                        ids.Add(key.Id);
                    }
                ids.Add(ways[w].Nodes[i]);
            }
            if (ids.Count > ways[w].Nodes.Length)
                Put(ways[w] with { Nodes = [.. ids] });
        }
        IntersectionCount = used.Count;
        Focus = used.Values.ToArray();
    }

    static Dictionary<(int Way, int Edge), Crossing[]> FindCrossings(
        Feature[] ways,
        Point[][] paths,
        CancellationToken token
    )
    {
        var points = new Dictionary<(long, long), Crossing>();
        static (long, long) Bucket(Point p) => ((long)Math.Round(p.X * 1e7), (long)Math.Round(p.Y * 1e7));
        for (int w = 0; w < ways.Length; w++)
        for (int i = 0; i < paths[w].Length; i++)
            points.TryAdd(Bucket(paths[w][i]), new(paths[w][i], ways[w].Nodes[i]));
        var cuts = new Dictionary<(int Way, int Edge), HashSet<Crossing>>();
        void Add(int w, int i, Crossing n)
        {
            if (ways[w].Nodes[i - 1] == n.NodeId || ways[w].Nodes[i] == n.NodeId)
                return;
            if (!cuts.TryGetValue((w, i), out var set))
                cuts[(w, i)] = set = [];
            set.Add(n);
        }
        // Index individual edges so long, mostly disjoint traces do not require all pairs.
        var index = new STRtree<(int Way, int Edge)>();
        var coordinates = paths
            .Select(path => path.Select(p => new Coordinate(p.X, p.Y)).ToArray())
            .ToArray();
        Envelope Bounds(int w, int i) => new(coordinates[w][i - 1], coordinates[w][i]);
        for (int w = 0; w < ways.Length; w++)
        for (int i = 1; i < paths[w].Length; i++)
            index.Insert(Bounds(w, i), (w, i));
        var intersector = new RobustLineIntersector();
        for (int a = 0; a < ways.Length; a++)
        for (int i = 1; i < paths[a].Length; i++)
        {
            token.ThrowIfCancellationRequested();
            foreach (var (b, j) in index.Query(Bounds(a, i)))
            {
                if (b <= a)
                    continue;
                intersector.ComputeIntersection(
                    coordinates[a][i - 1],
                    coordinates[a][i],
                    coordinates[b][j - 1],
                    coordinates[b][j]
                );
                if (intersector.IntersectionNum != 1)
                    continue;
                var crossing = intersector.GetIntersection(0);
                var p = new Point(crossing.X, crossing.Y);
                var start = paths[a][i - 1];
                var end = paths[a][i];
                var other = paths[b][j - 1];
                var last = paths[b][j];
                if ((p == start || p == end) && (p == other || p == last))
                    continue;
                var key = Bucket(p);
                if (!points.TryGetValue(key, out var n))
                    points[key] = n = new(p, null);
                if (
                    (p == start && ways[a].Nodes[i - 1] != n.NodeId)
                    || (p == end && ways[a].Nodes[i] != n.NodeId)
                    || (p == other && ways[b].Nodes[j - 1] != n.NodeId)
                    || (p == last && ways[b].Nodes[j] != n.NodeId)
                )
                    throw new InvalidOperationException(
                        "Merge coincident vertices before connecting intersections."
                    );
                Add(a, i, n);
                Add(b, j, n);
            }
        }
        return cuts.ToDictionary(
            pair => pair.Key,
            pair =>
            {
                var start = paths[pair.Key.Way][pair.Key.Edge - 1];
                return pair.Value.OrderBy(c => Geometry.Length(c.Position - start)).ToArray();
            }
        );
    }
}

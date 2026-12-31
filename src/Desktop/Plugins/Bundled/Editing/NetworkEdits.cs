using Avalonia;
using NetTopologySuite.Algorithm;
using NetTopologySuite.Index.Strtree;
using Coordinate = NetTopologySuite.Geometries.Coordinate;
using Envelope = NetTopologySuite.Geometries.Envelope;

namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    Feature SingleWay()
    {
        if (selection.Count != 1 || selection[0].Type != Kind.Way)
            throw new InvalidOperationException("Select one way.");
        return Get(selection[0]);
    }

    Point[] Path(Feature way) => way.Nodes.Select(id => Node(id).Position).ToArray();

    internal static (int Index, Point Point, double Distance) Nearest(IReadOnlyList<Point> points, Point p)
    {
        var best = double.PositiveInfinity;
        int index = 0;
        Point foot = default;
        for (int i = 1; i < points.Count; i++)
        {
            var q = Shape.Closest(p, points[i - 1], points[i]);
            var d = Geometry.Length(p - q);
            if (d >= best)
                continue;
            best = d;
            foot = q;
            index = i;
        }
        return (index, foot, best);
    }

    public void Connect(bool move, double radius)
    {
        var nodes = Selected().Where(f => f.Key.Type == Kind.Node).ToArray();
        var ways = selection.Where(k => k.Type == Kind.Way).ToArray();
        if (nodes.Length == 0 || ways.Length > 1)
            throw new InvalidOperationException("Select nodes and optionally one target way.");
        var hits = new List<(Feature Node, SnapTarget Hit)>();
        foreach (var node in nodes)
        {
            var p = node.Position;
            var best = double.PositiveInfinity;
            SnapTarget? hit = null;
            IEnumerable<Shape> candidates =
                ways.Length == 1
                    ? doc.Index.Shapes.TryGetValue(ways[0], out var target)
                        ? [target]
                        : []
                    : doc.Index.Intersecting(new Rect(p, default(Size)).Inflate(radius));
            foreach (var shape in candidates)
            {
                if (shape.Data.Key.Type != Kind.Way || shape.Data.Nodes.Contains(node.Key.Id))
                    continue;
                var (i, q, d) = Nearest(shape.Points, p);
                if (
                    i == 0
                    || d >= best
                    || (ways.Length == 0 && d > radius)
                    || q == shape.Points[i - 1]
                    || q == shape.Points[i]
                )
                    continue;
                hit = new(shape, q, i);
                best = d;
            }
            if (hit == null)
                throw new InvalidOperationException("Select a nearby segment or merge with its endpoint.");
            if (move)
                Position([node], [hit.Position]);
            hits.Add((node, hit));
        }
        if (move)
            foreach (var parent in Targets(nodes, []))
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
        if (ways.Length == 0 && nodes.Any(n => Ways(n.Key).Length > 1))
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

    public void DeleteSegment(int edge)
    {
        var w = SingleWay();
        Independent(w);
        if (edge < 1 || edge >= w.Nodes.Length || doc.IsArea(w))
            throw new InvalidOperationException("Choose an edge of a line.");
        var ids = w.Nodes.ToArray();
        if (w.Closed)
        {
            Put(w with { Nodes = [.. Valid(w, ids[edge..^1].Concat(ids[..edge]), true)] });
            return;
        }
        var left = ids[..edge];
        var right = ids[edge..];

        if (left.Length == 1 && right.Length == 1)
        {
            DeleteSegmentEnd(left[0], w);
            DeleteSegmentEnd(right[0], w);
            removed[w.Key] = w;
            Focus = [];
            return;
        }
        if (left.Length == 1 || right.Length == 1)
        {
            DeleteSegmentEnd(left.Length == 1 ? left[0] : right[0], w);
            Put(w with { Nodes = [.. Valid(w, left.Length == 1 ? right : left, true)] });
            return;
        }
        Pieces(w, left, right);
    }

    void DeleteSegmentEnd(long id, Feature way)
    {
        var node = Node(id);
        if (
            node.Tags.Count == 0
            && !way.Nodes.Skip(1).SkipLast(1).Contains(id)
            && doc.Users(node.Key).All(k => k == way.Key)
        )
            removed[node.Key] = node;
    }

    void Pieces(Feature way, long[] left, long[] right)
    {
        var second = NewWay(Valid(way, right, true)) with { Tags = new Dictionary<string, string>(way.Tags) };
        Put(way with { Nodes = [.. Valid(way, left, true)] });
        Put(second);
        UpdateSplitParents(way, [Get(way.Key), second]);
        Focus = [way.Key, second.Key];
    }

    public void SplitHere(Point p, double radius)
    {
        var w = SingleWay();
        var path = Path(w);
        var (edge, q, d) = Nearest(path, p);
        if (edge == 0 || w.Closed || d > radius)
            throw new InvalidOperationException("Click an open line.");
        var ids = w.Nodes.ToArray();
        if (q == path[edge - 1] || q == path[edge])
        {
            var i = q == path[edge] ? edge : edge - 1;
            Pieces(w, ids[..(i + 1)], ids[i..]);
            return;
        }
        var n = NewNode(q);
        Put(n);
        Pieces(w, [.. ids[..edge], n.Key.Id], [n.Key.Id, .. ids[edge..]]);
    }

    internal int IntersectionCount { get; private set; }

    public void Intersections()
    {
        var ways = Selected();
        if (ways.Length < 2 || ways.Any(w => w.Key.Type != Kind.Way))
            throw new InvalidOperationException("Select two or more ways.");
        if (ways.Any(w => w.Nodes.Length < 2))
            throw new InvalidOperationException("Choose complete ways.");
        var paths = ways.Select(Path).ToArray();
        var points = new Dictionary<(long, long), Feature>();
        static (long, long) Bucket(Point p) => ((long)Math.Round(p.X * 1e7), (long)Math.Round(p.Y * 1e7));
        foreach (var id in ways.SelectMany(w => w.Nodes).Distinct())
        {
            var n = Node(id);
            points.TryAdd(Bucket(n.Position), n);
        }
        var cuts = new Dictionary<(int Way, int Edge), HashSet<long>>();
        var used = new HashSet<Key>();
        void Add(int w, int i, Feature n)
        {
            if (ways[w].Nodes[i - 1] == n.Key.Id || ways[w].Nodes[i] == n.Key.Id)
                return;
            if (!cuts.TryGetValue((w, i), out var set))
                cuts[(w, i)] = set = [];
            set.Add(n.Key.Id);
            used.Add(n.Key);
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
                {
                    points[key] = n = NewNode(p);
                    Put(n);
                }
                if (
                    (p == start && ways[a].Nodes[i - 1] != n.Key.Id)
                    || (p == end && ways[a].Nodes[i] != n.Key.Id)
                    || (p == other && ways[b].Nodes[j - 1] != n.Key.Id)
                    || (p == last && ways[b].Nodes[j] != n.Key.Id)
                )
                    throw new InvalidOperationException(
                        "Merge coincident vertices before connecting intersections."
                    );
                Add(a, i, n);
                Add(b, j, n);
            }
        for (int w = 0; w < ways.Length; w++)
        {
            var ids = new List<long> { ways[w].Nodes[0] };
            for (int i = 1; i < paths[w].Length; i++)
            {
                if (cuts.TryGetValue((w, i), out var set))
                    ids.AddRange(set.OrderBy(id => Geometry.Length(Node(id).Position - paths[w][i - 1])));
                ids.Add(ways[w].Nodes[i]);
            }
            if (ids.Count > ways[w].Nodes.Length)
                Put(ways[w] with { Nodes = [.. ids] });
        }
        IntersectionCount = used.Count;
        Focus = used.ToArray();
    }
}

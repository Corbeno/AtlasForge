using Avalonia;

namespace AtlasForge;

internal sealed partial class TopologyEdit(Document document, IReadOnlyList<Key> keys)
    : SelectionEdit(document, keys)
{
    IEnumerable<Feature> Targets(Feature[] nodes, Feature[] ways) =>
        ways.Length > 0 ? ways : ParentWays(nodes);

    public void Split()
    {
        var features = Selected();
        var nodes = features.Where(f => f.Key.Type == Kind.Node).ToArray();
        var cuts = nodes.Select(n => n.Key.Id).ToHashSet();
        var focus = new List<Key>();
        foreach (var way in Targets(nodes, features.Where(f => f.Key.Type == Kind.Way).ToArray()))
        {
            var ids = way.Nodes;
            if (!ids.Any(cuts.Contains))
                continue;
            var members = new List<Member>();
            if (way.Closed)
            {
                var ring = ids[..^1];
                var start = ring.IndexOf(ring.First(cuts.Contains));
                ids = [.. ring[start..], .. ring[..start], ring[start]];
            }
            var breaks = Enumerable.Range(1, ids.Length - 2).Where(i => cuts.Contains(ids[i])).ToList();
            if (way.Closed && breaks.Count == 0)
                breaks.Add((ids.Length - 1) / 2);
            if (breaks.Count == 0)
                continue;
            var pieces = new List<Feature>();
            if (doc.IsArea(way))
                Independent(way);
            int from = 0;
            foreach (int end in breaks.Append(ids.Length - 1))
            {
                var part = Valid(way, ids[from..(end + 1)], true);
                var piece =
                    from == 0
                        ? way with
                        {
                            Nodes = [.. part],
                        }
                        : NewWay(part) with
                        {
                            Tags = new Dictionary<string, string>(way.Tags),
                        };
                if (doc.IsArea(way))
                {
                    members.Add(new(piece.Key, "outer"));
                    piece = piece with { Tags = new Dictionary<string, string>() };
                }
                pieces.Add(piece);
                Put(piece);
                focus.Add(piece.Key);
                from = end;
            }
            if (doc.IsArea(way))
                Multipolygon(members, new(way.Tags));
            else
                UpdateSplitParents(way, pieces);
        }
        if (focus.Count == 0)
            throw new InvalidOperationException("Select a vertex inside a line to split it.");
        Focus = focus;
    }

    public void Combine()
    {
        var features = Selected();
        if (features.Length < 2)
            throw new InvalidOperationException("Shift-click to select more than one feature.");
        var ways = features.Where(f => f.Key.Type == Kind.Way).ToList();
        var nodes = features.Where(f => f.Key.Type == Kind.Node).ToArray();

        bool joining = ways.Count > 1 && ways.All(w => !w.Closed) && nodes.Length == 0;
        if (!joining)
            foreach (var f in features)
                Independent(f);

        if (ways.Count == 0)
        {
            MergeNodes(nodes);
            return;
        }
        var keep = ways[0];
        if (joining)
        {
            // JoinLines stages the surviving way. No standalone vertices need remapping.
            JoinLines(ways, nodes);
            for (int i = 1; i < ways.Count; i++)
                Remove(ways[i]);
            Focus = [keep.Key];
            return;
        }
        var ids = nodes.Select(n => n.Key.Id).ToHashSet();
        var selectedWays = ways.Select(w => w.Key).ToHashSet();
        if (nodes.Any(n => doc.Users(n.Key).Any(k => !selectedWays.Contains(k))))
            throw new InvalidOperationException("A selected point belongs to another way.");
        if (ways.Count > 1 && ways.All(doc.IsArea))
        {
            if (TryUnion(ways, selectedWays, ids, features, out var roles) is not { } union)
            {
                if (nodes.Any(n => doc.Users(n.Key).Any()))
                    throw new InvalidOperationException("Select standalone points with separate areas.");
                CombineAreas(ways, nodes, roles);
                foreach (var node in nodes)
                    Remove(node);
                return;
            }
            keep = union;
        }
        else if (ways.Count > 1)
            keep = JoinLines(ways, nodes);
        else
            keep = keep with { Tags = Osm.MergeTags(features) };

        // Keep the geometry at an absorbed vertex without retaining the original point.
        var replacements = new Dictionary<long, long>();
        foreach (var id in keep.Nodes.Where(ids.Contains).Distinct())
        {
            var vertex = NewNode(Node(id).Position);
            Put(vertex);
            replacements[id] = vertex.Key.Id;
        }
        Put(keep with { Nodes = [.. keep.Nodes.Select(id => replacements.GetValueOrDefault(id, id))] });
        foreach (var f in features.Where(f => f.Key != keep.Key))
            Remove(f);
        Focus = [keep.Key];
    }

    Feature JoinLines(List<Feature> ways, Feature[] nodes)
    {
        var keep = ways[0];
        // Preserve the first way's direction even when it lies in the middle of the chain.
        var ends = new Dictionary<long, List<Feature>>(ways.Count + 1);
        foreach (var way in ways)
        {
            if (way.Closed || way.Nodes.Length < 2)
                throw new InvalidOperationException("Select open ways joined at their ends.");
            Add(way.Nodes[0], way);
            Add(way.Nodes[^1], way);
        }
        void Add(long id, Feature way)
        {
            if (!ends.TryGetValue(id, out var adjacent))
                ends[id] = adjacent = new(2);
            if (adjacent.Count == 2)
                throw new InvalidOperationException("Select a single chain without branches.");
            adjacent.Add(way);
        }
        var used = new HashSet<Key>(ways.Count) { keep.Key };
        var chain = new LinkedList<Feature>();
        chain.AddLast(keep);
        void Extend(long endpoint, bool forward)
        {
            while (true)
            {
                var pair = ends[endpoint];
                if (pair.Count == 1)
                    return;
                var way = used.Contains(pair[0].Key) ? pair[1] : pair[0];
                if (!used.Add(way.Key))
                    return;
                if ((forward ? way.Nodes[0] : way.Nodes[^1]) != endpoint)
                    way = Osm.Reversed(way, true);
                if (forward)
                    chain.AddLast(way);
                else
                    chain.AddFirst(way);
                endpoint = forward ? way.Nodes[^1] : way.Nodes[0];
            }
        }
        Extend(keep.Nodes[^1], true);
        Extend(keep.Nodes[0], false);
        if (chain.Count != ways.Count)
            throw new InvalidOperationException("Ways must form one connected chain.");
        var joined = chain.SelectMany(w => w.Nodes);
        var result = keep with
        {
            Nodes = [.. Valid(keep, joined)],
            Tags = Osm.MergeTags(chain.Concat(nodes)),
        };
        // Resolve original orientations before staging the replacement.
        var ordered = ways.Any(w => doc.Users(w.Key).Any()) ? chain.Select(w => Get(w.Key)).ToList() : null;
        Put(result);
        if (ordered != null)
            UpdateJoinedParents(ordered, result);
        return result;
    }

    public void Disconnect()
    {
        var features = Selected();
        var ways = features.Where(f => f.Key.Type == Kind.Way).ToArray();
        var nodes = features.Where(f => f.Key.Type == Kind.Node).ToArray();
        if (nodes.Length == 0)
            nodes = Nodes();
        var allowed = ways.Select(w => w.Key).ToHashSet();
        foreach (var node in nodes)
        {
            var all = Ways(node.Key);
            var targets = all.Where(w => allowed.Count == 0 || allowed.Contains(w.Key)).ToArray();
            if (targets.Length == all.Length)
                targets = targets.Skip(1).ToArray();
            foreach (var way in targets)
            {
                Independent(way);
                var copy = NewNode(node.Position);
                Put(copy);
                Put(way with { Nodes = [.. way.Nodes.Select(id => id == node.Key.Id ? copy.Key.Id : id)] });
            }
        }
        if (!HasChanges)
            throw new InvalidOperationException("Select a shared vertex or connected way.");
    }

    internal static bool CanExtract(Shape shape) =>
        (shape.Data.Key.Type == Kind.Way || shape.WayUses > 0)
        && (shape.Data.Tags.Count > 1 || shape.Data.Tags.Count == 1 && !shape.Data.Tags.ContainsKey("area"));

    internal static bool CanReverse(Feature node) =>
        node.Tags.Count != 0 && !Osm.Reversed(node, false).Tags.SequenceEqual(node.Tags);

    public void Extract(bool relations)
    {
        var focus = new List<Key>();
        foreach (var f in Selected())
        {
            var nodes = f.Nodes.Distinct().Select(Node).ToArray();
            if (f.Key.Type == Kind.Node && !Ways(f.Key).Any())
                throw new InvalidOperationException("Select a vertex or a way.");
            var point =
                f.Key.Type == Kind.Node
                    ? f.Position
                    : new Point(nodes.Average(n => n.Position.X), nodes.Average(n => n.Position.Y));
            var tags = new Dictionary<string, string>(f.Tags);
            tags.Remove("area");
            if (tags.Count == 0)
                throw new InvalidOperationException("There are no tags to extract.");
            var copy = NewNode(point) with { Tags = tags };
            Put(copy);
            Put(
                f with
                {
                    Tags = doc.IsArea(f)
                        ? new Dictionary<string, string>() { { "area", "yes" } }
                        : Feature.Empty,
                }
            );
            if (relations)
                foreach (var key in doc.Users(f.Key).Where(k => k.Type == Kind.Relation))
                {
                    var relation = Get(key);
                    if (relation.Get("type") != "site")
                        throw new InvalidOperationException(
                            "Use Extract without relations to keep this membership."
                        );
                    Put(
                        relation with
                        {
                            Members =
                            [
                                .. relation.Members.Select(m =>
                                    m.Ref == f.Key ? m with { Ref = copy.Key } : m
                                ),
                            ],
                        }
                    );
                }
            focus.Add(copy.Key);
        }
        Focus = focus;
    }

    public void Reverse()
    {
        foreach (var f in Selected())
        {
            Independent(f);
            var reversed = Osm.Reversed(f, false);
            if (f.Key.Type == Kind.Node && reversed.Tags.SequenceEqual(f.Tags))
                throw new InvalidOperationException("Select a line or a directional point.");
            Put(reversed);
        }
    }
}

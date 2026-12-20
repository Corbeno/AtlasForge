using Avalonia;

namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    static long[] Valid(Feature way, IEnumerable<long> ids, bool splitting = false)
    {
        var result = new List<long>();
        foreach (var id in ids)
            if (result.Count == 0 || result[^1] != id)
                result.Add(id);
        if (!splitting && way.Closed && result.Count > 0 && result[^1] != result[0])
            result.Add(result[0]);
        if (result.Count < 2 || result.Distinct().Count() < (result[0] == result[^1] ? 3 : 2))
            throw new InvalidOperationException("This edit would leave an invalid way.");
        return result.ToArray();
    }

    public void Delete()
    {
        var keys = selection.ToHashSet();
        foreach (var f in Selected())
        {
            Independent(f);
            if (f.Key.Type == Kind.Node)
                foreach (var w in Ways(f.Key).Where(w => !keys.Contains(w.Key)))
                    Put(w with { Nodes = [.. Valid(w, w.Nodes.Where(id => id != f.Key.Id))] });
            removed[f.Key] = f;
        }
        foreach (var id in Selected().SelectMany(f => f.Nodes).Distinct())
        {
            var key = Key.N(id);
            if (doc.Find(key) is { } node && doc.Users(key).All(keys.Contains))
                removed[key] = node;
        }
        Focus = [];
    }

    Feature[] Targets(Feature[] nodes, Feature[] ways) =>
        ways.Length > 0 ? ways : nodes.SelectMany(n => Ways(n.Key)).DistinctBy(w => w.Key).ToArray();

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
                Put(piece);
                focus.Add(piece.Key);
                from = end;
            }
            if (doc.IsArea(way))
                Multipolygon(members, new(way.Tags));
        }
        if (focus.Count == 0)
            throw new InvalidOperationException("Select a vertex inside a line to split it.");
        Focus = focus;
    }

    static Dictionary<string, string> MergeTags(IEnumerable<Feature> features)
    {
        var tags = new Dictionary<string, string>();
        foreach (var f in features)
        foreach (var (key, value) in f.Tags)
        {
            if (tags.TryGetValue(key, out var old) && old != value)
                throw new InvalidOperationException($"Resolve conflicting {key} values before combining.");
            tags[key] = value;
        }
        return tags;
    }

    public void Combine()
    {
        var features = Selected();
        if (features.Length < 2)
            throw new InvalidOperationException("Shift-click to select more than one feature.");
        var ways = features.Where(f => f.Key.Type == Kind.Way).ToList();
        var nodes = features.Where(f => f.Key.Type == Kind.Node).ToArray();
        var keep = ways.FirstOrDefault() ?? nodes[0];
        foreach (var f in features)
            Independent(f);
        if (ways.Count == 0)
        {
            var ids = nodes.Select(n => n.Key.Id).ToHashSet();
            foreach (var w in Targets(nodes, []))
                Put(
                    w with
                    {
                        Nodes = [.. Valid(w, w.Nodes.Select(id => ids.Contains(id) ? keep.Key.Id : id))],
                    }
                );
            Put(keep with { Tags = MergeTags(nodes) });
        }
        else if (nodes.Length > 0)
        {
            if (ways.Count != 1 || nodes.Any(n => doc.Users(n.Key).Any()))
                throw new InvalidOperationException("Combine standalone points with a single way.");
            Put(keep with { Tags = MergeTags(features) });
        }
        else if (ways.All(w => doc.IsArea(w)))
        {
            CombineAreas(ways);
            return;
        }
        else
        {
            if (ways.Any(w => w.Closed))
                throw new InvalidOperationException("Select open ways joined at their ends.");
            var joined = keep.Nodes.ToList();
            var ordered = new List<Feature> { keep };
            ways.Remove(keep);
            while (ways.Count > 0)
            {
                bool End(long id) => id == joined[0] || id == joined[^1];
                var next = ways.FirstOrDefault(w => End(w.Nodes[0]) || End(w.Nodes[^1]))
                    ?? throw new InvalidOperationException("Ways must form one connected chain.");
                ways.Remove(next);
                var append = next.Nodes[0] == joined[^1] || next.Nodes[^1] == joined[^1];
                if (append ? next.Nodes[0] != joined[^1] : next.Nodes[^1] != joined[0])
                    next = Reversed(next, true);
                if (append)
                    joined.AddRange(next.Nodes[1..]);
                else
                    joined.InsertRange(0, next.Nodes[..^1]);
                ordered.Add(next);
            }
            Put(keep with { Nodes = [.. Valid(keep, joined)], Tags = MergeTags(ordered) });
        }
        foreach (var f in features.Where(f => f.Key != keep.Key))
            removed[f.Key] = f;
        Focus = [keep.Key];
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
        if (updates.Count == 0)
            throw new InvalidOperationException("Select a shared vertex or connected way.");
    }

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

    static Feature Reversed(Feature f, bool preserveTravel)
    {
        string Flip(string s) =>
            s switch
            {
                "left" => "right",
                "right" => "left",
                "forward" => "backward",
                "backward" => "forward",
                "up" => "down",
                "down" => "up",
                _ => s,
            };
        var tags = new Dictionary<string, string>();
        foreach (var (key, value) in f.Tags)
        {
            var name = string.Join(":", key.Split(':').Select(Flip));
            tags[name] = key switch
            {
                "oneway" when preserveTravel => value switch
                {
                    "yes" or "1" or "true" => "-1",
                    "-1" => "yes",
                    _ => value,
                },
                "incline" when value.Length > 0 && (char.IsDigit(value[0]) || value[0] is '-' or '+') =>
                    value.StartsWith('-') ? value[1..] : "-" + value.TrimStart('+'),
                "direction" when int.TryParse(value, out var degrees) => ((degrees + 180) % 360).ToString(),
                "incline" or "direction" or "sidewalk" or "shoulder" or "conveying" => Flip(value),
                _ => value,
            };
        }
        return f with { Nodes = [.. f.Nodes.Reverse()], Tags = tags };
    }

    public void Reverse()
    {
        foreach (var f in Selected())
        {
            Independent(f);
            var reversed = Reversed(f, false);
            if (f.Key.Type == Kind.Node && reversed.Tags.SequenceEqual(f.Tags))
                throw new InvalidOperationException("Select a line or a directional point.");
            Put(reversed);
        }
    }
}

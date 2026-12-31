namespace AtlasForge.Core;

public static partial class Osm
{
    static InvalidOperationException Incompatible(Feature relation) =>
        new(
            $"Cannot safely update {relation.Key} ({relation.Get("type")}). Check its members, roles and connections."
        );

    static Feature LoadedMember(IReadOnlyDictionary<Key, Feature> items, Member member)
    {
        if (
            !items.TryGetValue(member.Ref, out var f)
            || f.Key.Type == Kind.Way
                && (f.Nodes.Length < 2 || f.Nodes.Any(id => !items.ContainsKey(Key.N(id))))
        )
            throw new InvalidOperationException(
                $"Load {member.Ref} and its geometry before editing the relation."
            );
        return f;
    }

    static bool Meets(Feature way, long id) => way.Nodes[0] == id || way.Nodes[^1] == id;

    static bool RouteBackwards(
        IReadOnlyDictionary<Key, Feature> items,
        Feature relation,
        int index,
        Feature way
    )
    {
        var role = relation.Members[index].Role;
        if (role == "backward")
            return true;
        if (role == "forward")
            return false;
        if (role != "")
            throw Incompatible(relation);
        bool? reverse = null;
        foreach (var offset in new[] { -1, 1 })
        {
            // Stops and platforms can be interleaved with the path. Only the
            // closest traversed way on each side can establish direction.
            for (int i = index + offset; i >= 0 && i < relation.Members.Length; i += offset)
            {
                var m = relation.Members[i];
                if (m.Ref.Type != Kind.Way || m.Role is not ("" or "forward" or "backward"))
                    continue;
                var neighbor = LoadedMember(items, m);
                var start = Meets(neighbor, way.Nodes[0]);
                var end = Meets(neighbor, way.Nodes[^1]);
                if (start == end)
                    break;
                var backwards = offset < 0 ? end : start;
                if (reverse.HasValue && reverse != backwards)
                    throw Incompatible(relation);
                reverse = backwards;
                break;
            }
        }
        return reverse ?? false;
    }

    static bool TouchesVia(Feature way, Feature via) =>
        via.Key.Type == Kind.Node
            ? Meets(way, via.Key.Id)
            : via.Key.Type == Kind.Way && (Meets(way, via.Nodes[0]) || Meets(way, via.Nodes[^1]));

    /// <summary>Rewrite every occurrence of a split way. Supply the pieces in the original way's direction.
    /// Supply current members and their nodes in items, including earlier staged edits.</summary>
    public static Feature SplitWayMembers(
        IReadOnlyDictionary<Key, Feature> items,
        Feature relation,
        Feature original,
        IReadOnlyList<Feature> pieces
    )
    {
        if (
            original.Key.Type != Kind.Way
            || original.Nodes.Length < 2
            || pieces.Count < 2
            || pieces.Any(w => w.Key.Type != Kind.Way || w.Nodes.Length < 2)
            || pieces.Zip(pieces.Skip(1)).Any(pair => pair.First.Nodes[^1] != pair.Second.Nodes[0])
        )
            throw Incompatible(relation);
        var type = relation.Get("type");
        var result = new List<Member>();
        for (int i = 0; i < relation.Members.Length; i++)
        {
            var m = relation.Members[i];
            if (m.Ref != original.Key)
            {
                result.Add(m);
                continue;
            }
            IEnumerable<Feature> ordered = pieces;
            switch (type)
            {
                case "multipolygon" or "boundary" when m.Role is "outer" or "inner" or "":
                    break;
                case "route":
                    if (RouteBackwards(items, relation, i, original))
                        ordered = pieces.Reverse();
                    break;
                case "restriction" when m.Role is "from" or "to":
                {
                    var via = relation
                        .Members.Where(x => x.Role == "via")
                        .Select(x => LoadedMember(items, x))
                        .ToArray();
                    var touching = pieces.Where(w => via.Any(v => TouchesVia(w, v))).ToArray();
                    if (touching.Length != 1)
                        throw Incompatible(relation);
                    ordered = touching;
                    break;
                }
                case "restriction" when m.Role == "via":
                {
                    var previous = relation.Members.Take(i).LastOrDefault(x => x.Role == "via")
                        ?? relation.Members.FirstOrDefault(x => x.Role == "from");
                    if (previous == null)
                        throw Incompatible(relation);
                    var entry = LoadedMember(items, previous);
                    if (TouchesVia(pieces[0], entry) == TouchesVia(pieces[^1], entry))
                        throw Incompatible(relation);
                    if (TouchesVia(pieces[^1], entry))
                        ordered = pieces.Reverse();
                    break;
                }
                default:
                    throw Incompatible(relation);
            }
            result.AddRange(ordered.Select(w => new Member(w.Key, m.Role)));
        }
        return relation with { Members = [.. result] };
    }

    /// <summary>Collapse compatible runs of members into a joined way. Pass the original ways in
    /// their order along the joined geometry. Reject partial routes and conflicting roles.</summary>
    public static Feature CombineWayMembers(Feature relation, IReadOnlyList<Feature> ways, Feature joined)
    {
        if (
            ways.Count < 2
            || ways.Any(w => w.Key.Type != Kind.Way || w.Nodes.Length < 2)
            || joined.Key.Type != Kind.Way
            || joined.Nodes.Length < 2
        )
            throw Incompatible(relation);
        var keys = ways.Select(w => w.Key).ToArray();
        var selected = keys.ToHashSet();
        var members = relation.Members;
        var matches = members.Where(m => selected.Contains(m.Ref)).ToArray();
        if (matches.Length == 0)
            return relation;
        var type = relation.Get("type");
        if (type == "restriction" && matches.Length == 1 && matches[0].Role is "from" or "to")
            return relation with
            {
                Members = [.. members.Select(m => m == matches[0] ? m with { Ref = joined.Key } : m)],
            };
        var ring = type is "multipolygon" or "boundary";
        if (ring)
        {
            if (
                matches.Length != keys.Length
                || !selected.SetEquals(matches.Select(m => m.Ref))
                || matches.Any(m => m.Role != matches[0].Role || m.Role is not ("inner" or "outer" or ""))
            )
                throw Incompatible(relation);
        }
        else if (type != "route" && !(type == "restriction" && matches.All(m => m.Role == "via")))
            throw Incompatible(relation);
        var result = new List<Member>();
        bool seen = false;
        for (int i = 0; i < members.Length; i++)
        {
            var m = members[i];
            if (!selected.Contains(m.Ref))
            {
                result.Add(m);
                continue;
            }
            if (ring)
            {
                if (!seen)
                    result.Add(new(joined.Key, m.Role));
                seen = true;
                continue;
            }
            var run = members.Skip(i).Take(keys.Length).ToArray();
            if (
                run.Any(x => x.Role != m.Role)
                || (
                    !run.Select(x => x.Ref).SequenceEqual(keys)
                    && !run.Select(x => x.Ref).SequenceEqual(keys.Reverse())
                )
            )
                throw Incompatible(relation);
            if (type == "route")
            {
                if (m.Role is not ("" or "forward" or "backward"))
                    throw Incompatible(relation);
                if (m.Role != "")
                {
                    if ((m.Role == "forward") != (m.Ref == keys[0]))
                        throw Incompatible(relation);
                    var start = joined.Nodes[0];
                    foreach (var way in ways)
                    {
                        if (way.Nodes[0] != start)
                            throw Incompatible(relation);
                        start = way.Nodes[^1];
                    }
                }
            }
            result.Add(new(joined.Key, m.Role));
            i += keys.Length - 1;
        }
        return relation with { Members = [.. result] };
    }

    /// <summary>Check that all from and to ways reach the via node or the ordered chain of via ways.</summary>
    public static bool RestrictionConnected(Feature relation, IReadOnlyDictionary<Key, Feature> items)
    {
        if (relation.Get("type") != "restriction" || relation.Members.Any(m => !items.ContainsKey(m.Ref)))
            return false;
        Feature[] Role(string role) =>
            relation.Members.Where(m => m.Role == role).Select(m => items[m.Ref]).ToArray();
        var from = Role("from");
        var to = Role("to");
        var via = Role("via");
        if (
            from.Length == 0
            || to.Length == 0
            || via.Length == 0
            || from.Concat(to).Any(w => w.Key.Type != Kind.Way || w.Nodes.Length < 2)
        )
            return false;
        if (via.Length == 1 && via[0].Key.Type == Kind.Node)
            return from.Concat(to).All(w => Meets(w, via[0].Key.Id));
        if (via.Any(w => w.Key.Type != Kind.Way || w.Nodes.Length < 2))
            return false;
        foreach (var start in new[] { via[0].Nodes[0], via[0].Nodes[^1] })
        {
            if (!from.All(w => Meets(w, start)))
                continue;
            var end = start;
            bool connected = true;
            foreach (var w in via)
            {
                if (!Meets(w, end))
                {
                    connected = false;
                    break;
                }
                end = w.Nodes[0] == end ? w.Nodes[^1] : w.Nodes[0];
            }
            if (connected && to.All(w => Meets(w, end)))
                return true;
        }
        return false;
    }
}

namespace AtlasForge;

internal sealed partial class FeatureEdit
{
    Key[] Parents(Key key) => doc.Users(key).Where(k => k.Type == Kind.Relation).ToArray();

    // Resolve only the affected members. A document can contain millions of unrelated objects.
    Dictionary<Key, Feature> MemberGeometry(Feature relation)
    {
        var items = new Dictionary<Key, Feature>();
        foreach (var member in relation.Members)
        {
            var f = Get(member.Ref);
            items[f.Key] = f;
            foreach (var id in f.Nodes)
                items[Key.N(id)] = Node(id);
        }
        return items;
    }

    void ValidateParent(Feature relation)
    {
        var items = MemberGeometry(relation);
        switch (relation.Get("type"))
        {
            case "multipolygon" or "boundary":
                if (Osm.RelationRings(items, relation).Length == 0)
                    throw new InvalidOperationException($"Check the boundaries of {relation.Key}.");
                break;
            case "restriction":
                if (!Osm.RestrictionConnected(relation, items))
                    throw new InvalidOperationException(
                        $"The edit would break {relation.Key}'s turn restriction."
                    );
                break;
            case "route" or "site":
                break;
            default:
                throw new InvalidOperationException(
                    $"Unsupported parent {relation.Key}. Review its membership first."
                );
        }
    }

    void UpdateSplitParents(Feature original, List<Feature> pieces)
    {
        foreach (var parent in Parents(original.Key))
        {
            var relation = Get(parent);
            var changed = Osm.SplitWayMembers(MemberGeometry(relation), relation, original, pieces);
            ValidateParent(changed);
            Put(changed);
        }
    }

    void UpdateJoinedParents(List<Feature> chain, Feature joined)
    {
        foreach (var parent in chain.SelectMany(w => Parents(w.Key)).Distinct())
        {
            var changed = Osm.CombineWayMembers(Get(parent), chain, joined);
            ValidateParent(changed);
            Put(changed);
        }
    }

    void CheckSubstitution(Feature source, Feature target, Feature relation)
    {
        if (relation.Get("type") == "route" && source.Key.Type == Kind.Way)
        {
            if (
                source.Nodes.Length < 2
                || target.Nodes.Length < 2
                || source.Nodes[0] != target.Nodes[0]
                || source.Nodes[^1] != target.Nodes[^1]
            )
                throw new InvalidOperationException("Retain both route endpoints and their direction.");
        }
        ValidateParent(relation);
    }

    public void ReplaceMembership()
    {
        if (
            selection.Count != 2
            || selection[0].Type != selection[1].Type
            || selection[0].Type == Kind.Relation
        )
            throw new InvalidOperationException(
                "Select the original member, then another node or way of the same kind."
            );
        var source = Get(selection[0]);
        var target = Get(selection[1]);
        var parents = Parents(source.Key);
        if (parents.Length == 0)
            throw new InvalidOperationException("The first object has no parent relations.");
        foreach (var key in parents)
        {
            var relation = Get(key);
            if (relation.Members.Any(m => m.Ref == target.Key))
                throw new InvalidOperationException($"{target.Key} is already in {key}.");
            var changed = relation with
            {
                Members =
                [
                    .. relation.Members.Select(m => m.Ref == source.Key ? m with { Ref = target.Key } : m),
                ],
            };
            CheckSubstitution(source, target, changed);
            Put(changed);
        }
        Focus = [target.Key];
    }

    void RetireVertices(Feature original, IEnumerable<long> retained)
    {
        foreach (var id in original.Nodes.Except(retained))
        {
            if (Protected(original, id))
                throw new InvalidOperationException($"Keep tagged or shared node {id} in the outline.");
            var n = Node(id);
            removed[n.Key] = n;
        }
    }

    public void ReplaceGeometry()
    {
        if (selection.Count != 2 || selection.Any(k => k.Type != Kind.Way))
            throw new InvalidOperationException("Select the original way, then its replacement.");
        var original = Get(selection[0]);
        var donor = Get(selection[1]);
        Independent(donor);
        if (original.Closed != donor.Closed || original.Nodes.Length < 2 || donor.Nodes.Length < 2)
            throw new InvalidOperationException("Select two open lines or two closed outlines.");
        CheckPath(Path(donor), donor.Closed);
        var changed = original with { Nodes = donor.Nodes, Tags = Osm.MergeTags([original, donor]) };
        RetireVertices(original, changed.Nodes);
        Put(changed);
        foreach (var parent in Parents(original.Key))
            CheckSubstitution(original, changed, Get(parent));
        removed[donor.Key] = donor;
        Focus = [original.Key];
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
        var additions = ways.Where(w => !original.Members.Any(m => m.Ref == w.Key))
            .Select(w => new Member(w.Key, ""));
        var pending = original with { Members = original.Members.AddRange(additions) };
        var relation = EditingPlugin.InferRoles(doc, pending) ?? pending;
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

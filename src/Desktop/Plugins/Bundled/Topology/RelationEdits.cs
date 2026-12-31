namespace AtlasForge;

internal sealed partial class TopologyEdit
{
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
        if (Keys.Count != 2 || Keys[0].Type != Keys[1].Type || Keys[0].Type == Kind.Relation)
            throw new InvalidOperationException(
                "Select the original member, then another node or way of the same kind."
            );
        var source = Get(Keys[0]);
        var target = Get(Keys[1]);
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

    public void ReplaceGeometry()
    {
        if (Keys.Count != 2 || Keys.Any(k => k.Type != Kind.Way))
            throw new InvalidOperationException("Select the original way, then its replacement.");
        var original = Get(Keys[0]);
        var donor = Get(Keys[1]);
        Independent(donor);
        if (original.Closed != donor.Closed || original.Nodes.Length < 2 || donor.Nodes.Length < 2)
            throw new InvalidOperationException("Select two open lines or two closed outlines.");
        CheckPath(Path(donor), donor.Closed);
        var changed = original with { Nodes = donor.Nodes, Tags = Osm.MergeTags([original, donor]) };
        RetireVertices(original, changed.Nodes);
        Put(changed);
        foreach (var parent in Parents(original.Key))
            CheckSubstitution(original, changed, Get(parent));
        Remove(donor);
        Focus = [original.Key];
    }
}

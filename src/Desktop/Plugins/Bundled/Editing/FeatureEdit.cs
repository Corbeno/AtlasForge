namespace AtlasForge;

internal sealed partial class FeatureEdit(Document document, IReadOnlyList<Key> keys, bool isPreview = false)
    : SelectionEdit(document, keys, isPreview)
{
    public void MergeDraggedNode()
    {
        var nodes = Selected();
        foreach (var n in nodes)
            Independent(n);
        MergeNodes(nodes);
    }

    public void Delete()
    {
        var keys = Keys.ToHashSet();
        var parents = new HashSet<Key>();
        var selected = Selected();
        foreach (var f in selected)
        {
            Independent(f);
            if (f.Key.Type == Kind.Node)
                parents.UnionWith(doc.Users(f.Key));
            Remove(f);
        }
        parents.ExceptWith(keys);
        foreach (var parent in parents)
        {
            var w = Get(parent);
            Put(w with { Nodes = [.. Valid(w, w.Nodes.Where(id => !keys.Contains(Key.N(id))))] });
        }
        foreach (var id in selected.SelectMany(f => f.Nodes).Distinct())
        {
            var key = Key.N(id);
            if (doc.Find(key) is { } node && doc.Users(key).All(keys.Contains))
                Remove(node);
        }
        Focus = [];
    }
}

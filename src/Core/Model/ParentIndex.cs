namespace AtlasForge.Core;

// Most vertices belong to one way. A second distinct parent promotes the
// entry to a set. Visits count repeated references even in a single way.
internal sealed class ParentIndex
{
    readonly Dictionary<Key, (Key Single, HashSet<Key>? Shared, int Visits)> entries = new();

    internal void Update(Key child, Key parent, bool attach, bool vertex = false)
    {
        if (!entries.TryGetValue(child, out var entry))
        {
            if (attach)
                entries.Add(child, (parent, null, vertex ? 1 : 0));
            return;
        }
        if (vertex)
            entry.Visits += attach ? 1 : -1;
        if (entry.Shared is { } shared)
        {
            if (attach)
                shared.Add(parent);
            else if (shared.Remove(parent) && shared.Count == 1)
                entry = (shared.First(), null, entry.Visits);
        }
        else if (attach && entry.Single != parent)
            entry = (default, [entry.Single, parent], entry.Visits);
        else if (!attach && entry.Single == parent)
        {
            entries.Remove(child);
            return;
        }
        entries[child] = entry;
    }

    internal void IncludeParents(Key child, HashSet<Key> target, Kind? kind = null)
    {
        if (!entries.TryGetValue(child, out var entry))
            return;
        if (entry.Shared != null)
        {
            foreach (var parent in entry.Shared)
                if (kind == null || parent.Type == kind)
                    target.Add(parent);
        }
        else if (kind == null || entry.Single.Type == kind)
            target.Add(entry.Single);
    }

    internal bool HasParents(Key key) => entries.ContainsKey(key);

    internal IEnumerable<Key> Users(Key k)
    {
        if (!entries.TryGetValue(k, out var entry))
            yield break;
        if (entry.Shared == null)
            yield return entry.Single;
        else
            foreach (var key in entry.Shared)
                yield return key;
    }

    internal int WayUses(long id) => entries.GetValueOrDefault(Key.N(id)).Visits;

    internal bool IsJunction(Key key)
    {
        if (entries.GetValueOrDefault(key).Shared is not { } shared)
            return false;
        int ways = 0;
        foreach (var parent in shared)
            if (parent.Type == Kind.Way && ++ways == 2)
                return true;
        return false;
    }

    internal bool HoverOnly(Key key, int uses, Document document)
    {
        if (uses <= 1)
            return uses == 1;
        // Multiple visits from a single way always leave the vertex visible.
        if (entries[key].Shared is not { } shared)
            return false;
        int areas = 0;
        foreach (var parent in shared)
        {
            if (parent.Type != Kind.Way)
                continue;
            if (!document.IsArea(document.Find(parent)!))
                return false;
            areas++;
        }
        // More visits than distinct areas means a boundary revisits this node.
        return areas == uses;
    }
}

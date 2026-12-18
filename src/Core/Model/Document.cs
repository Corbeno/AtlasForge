using Avalonia;

namespace AtlasForge.Core;

public record Edit(Feature? Before, Feature? After);

public record Step(Edit[] Edits, long From, long To);

public class Document
{
    public readonly Dictionary<Key, Feature> Items = new();
    public readonly Dictionary<Key, Feature> Removed = new();
    public readonly Dictionary<Key, HashSet<Key>> Parents = new();
    public readonly SpatialIndex Index = new();
    public readonly Stack<Step> Undo = new();
    public readonly Stack<Step> Redo = new();
    long next = -1;
    long revision;
    public long State;
    public long Saved;
    public int Changes;
    public bool Dirty => Saved != State;

    public long Allocate() => next--;

    public Feature? Find(Key key) => Items.GetValueOrDefault(key);

    public IEnumerable<Key> Users(Key k) => Parents.TryGetValue(k, out var set) ? set : Array.Empty<Key>();

    public Feature Node(Point pt) => new(Key.N(Allocate()), 0, Mercator.Clamp(pt), [], Feature.Empty);

    public Feature Way(long[] ids, bool area) =>
        new(new(Kind.Way, Allocate()), 0, default, ids, area ? new() { { "area", "yes" } } : Feature.Empty);

    readonly HashSet<Key> sharedChanges = new();

    void Link(Feature item, bool attach)
    {
        void Register(Key k)
        {
            bool wasShared =
                k.Type == Kind.Node && Parents.TryGetValue(k, out var before) && before.Count > 1;
            if (attach)
            {
                if (!Parents.TryGetValue(k, out var set))
                    Parents[k] = set = new();
                set.Add(item.Key);
            }
            else if (Parents.TryGetValue(k, out var set) && set.Remove(item.Key) && set.Count == 0)
                Parents.Remove(k);
            if (
                k.Type == Kind.Node
                && wasShared != (Parents.TryGetValue(k, out var after) && after.Count > 1)
            )
                sharedChanges.Add(k);
        }
        foreach (var id in item.Nodes)
            Register(Key.N(id));
        if (item.Members != null)
            foreach (var m in item.Members)
                Register(m.Ref);
    }

    public void Merge(IEnumerable<Feature> items)
    {
        var added = new List<Key>();
        foreach (var f in items)
        {
            if (Items.ContainsKey(f.Key) || Removed.ContainsKey(f.Key))
                continue;
            if (f.Key.Id <= next)
                next = f.Key.Id - 1;
            if (f.Action != null)
                Changes++;
            if (f.Action == "delete")
            {
                Removed.Add(f.Key, f);
                continue;
            }
            Items.Add(f.Key, f);
            Link(f, true);
            added.Add(f.Key);
        }
        Refresh(added);
    }

    void Refresh(IEnumerable<Key> keys)
    {
        var affected = new HashSet<Key>(keys);
        foreach (var k in affected.ToArray())
            if (k.Type == Kind.Node && Parents.TryGetValue(k, out var ways))
                affected.UnionWith(ways);
        affected.UnionWith(sharedChanges);
        sharedChanges.Clear();
        foreach (var k in affected)
            if (k.Type != Kind.Relation)
                Index.Update(k, this);
    }

    public void Commit(IEnumerable<Feature> updates, Feature? delete = null) =>
        CommitBatch(updates, delete == null ? [] : [delete]);

    /// <summary>Apply changes together, checking references against the resulting document.</summary>
    public void CommitBatch(IEnumerable<Feature> updates, IEnumerable<Feature> deletions)
    {
        var edits = updates
            .Select(f => new Edit(Find(f.Key), f with { Action = f.Key.Id < 0 ? "create" : "modify" }))
            .ToList();
        var removed = deletions.ToDictionary(f => f.Key);
        var changed = edits.ToDictionary(e => e.After!.Key, e => e.After!);
        foreach (var delete in removed.Values)
        {
            if (
                Find(delete.Key) != delete
                || changed.ContainsKey(delete.Key)
                || Users(delete.Key).Any(k => !removed.ContainsKey(k) && !changed.ContainsKey(k))
            )
                throw new InvalidOperationException("This object is still referenced.");
            edits.Add(new(delete, delete.Key.Id < 0 ? null : delete with { Action = "delete" }));
        }
        if (
            removed.Count > 0
            && changed.Values.Any(f =>
                f.Nodes.Any(id => removed.ContainsKey(Key.N(id)))
                || f.Members?.Any(m => removed.ContainsKey(m.Ref)) == true
            )
        )
            throw new InvalidOperationException("This object is still referenced.");
        if (edits.Count == 0)
            return;
        var step = new Step(edits.ToArray(), State, ++revision);
        Apply(step, true);
        Undo.Push(step);
        Redo.Clear();
    }

    public void History(bool forward)
    {
        if (!(forward ? Redo : Undo).TryPop(out var step))
            return;
        Apply(step, forward);
        (forward ? Undo : Redo).Push(step);
    }

    void Apply(Step step, bool forward)
    {
        var changed = new List<Key>();
        foreach (var e in step.Edits)
        {
            var k = (e.Before ?? e.After)!.Key;
            var f = forward ? e.After : e.Before;
            if (Items.Remove(k, out var old))
            {
                Link(old, false);
                if (old.Action != null)
                    Changes--;
            }
            if (Removed.Remove(k))
                Changes--;
            if (f != null)
            {
                if (f.Action == "delete")
                    Removed[k] = f;
                else
                {
                    Items[k] = f;
                    Link(f, true);
                }
                if (f.Action != null)
                    Changes++;
            }
            changed.Add(k);
        }
        State = forward ? step.To : step.From;
        Refresh(changed);
    }

    public Feature[] Snapshot(bool diff) =>
        Items.Values.Where(f => !diff || f.Action != null).Concat(Removed.Values).ToArray();
}

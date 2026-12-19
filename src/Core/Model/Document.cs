using Avalonia;

namespace AtlasForge.Core;

public record Edit(Feature? Before, Feature? After)
{
    // Unsaved changes expose deletions as missing features. Keep the export records for history.
    internal Feature? DeletedBefore { get; init; }
    internal Feature? DeletedAfter { get; init; }
}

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
    readonly Dictionary<Key, Edit> unsaved = new();
    public int Changes;
    public bool Dirty => unsaved.Count != 0;

    /// <summary>Net map edits since loading or saving. A missing side means creation or deletion.</summary>
    public IReadOnlyCollection<Edit> UnsavedChanges => unsaved.Values;

    /// <summary>Use the edits captured alongside a successful full snapshot as the new baseline.</summary>
    public void MarkSaved(Edit[] snapshotChanges)
    {
        // Only these keys changed baseline. Edits made while writing the file still count.
        foreach (var edit in snapshotChanges)
        {
            var key = (edit.After ?? edit.Before!).Key;
            Track(key, edit.After ?? edit.DeletedAfter, Stored(key));
        }
    }

    Feature? Stored(Key key) => Find(key) ?? Removed.GetValueOrDefault(key);

    static Feature? Live(Feature? feature) => feature?.Action == "delete" ? null : feature;

    void Track(Key key, Feature? before, Feature? after)
    {
        var original = Live(before);
        var current = Live(after);
        if (SameContent(original, current))
            unsaved.Remove(key);
        else
            unsaved[key] = new(original, current)
            {
                DeletedBefore = original == null ? before : null,
                DeletedAfter = current == null ? after : null,
            };
    }

    // Action describes the export queue, which survives a workspace save.
    static bool SameContent(Feature? a, Feature? b) =>
        ReferenceEquals(a, b)
        || (
            a != null
            && b != null
            && a.Version == b.Version
            && a.Position == b.Position
            && a.Nodes.AsSpan().SequenceEqual(b.Nodes)
            && a.Members.AsSpan().SequenceEqual(b.Members)
            && a.Tags.Count == b.Tags.Count
            && a.Tags.All(pair => b.Tags.GetValueOrDefault(pair.Key) == pair.Value)
        );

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
        Record(edits);
    }

    void Record(List<Edit> edits)
    {
        if (edits.Count == 0)
            return;
        var step = new Step(edits.ToArray(), State, ++revision);
        Apply(step, true);
        Undo.Push(step);
        Redo.Clear();
    }

    /// <summary>Restore unsaved objects to their saved state together in one undoable step.</summary>
    public void Revert(IEnumerable<Key> keys)
    {
        var restore = new Dictionary<Key, Feature?>();
        var pending = new Queue<Key>(keys);
        while (pending.TryDequeue(out var key))
        {
            if (restore.ContainsKey(key) || !unsaved.TryGetValue(key, out var edit))
                continue;
            restore.Add(key, edit.Before ?? edit.DeletedBefore);
            // Restoring a deleted way or relation may require restoring its deleted members.
            if (edit.Before is not { } original)
                continue;
            foreach (var id in original.Nodes)
                if (Find(Key.N(id)) == null)
                    pending.Enqueue(Key.N(id));
            foreach (var member in original.Members ?? [])
                if (Find(member.Ref) == null)
                    pending.Enqueue(member.Ref);
        }

        // Reinsert individually restored vertices when only deletions changed the node order.
        var restoredNodes = restore
            .Where(pair => pair.Key.Type == Kind.Node && pair.Value != null && Find(pair.Key) == null)
            .Select(pair => pair.Key.Id)
            .ToHashSet();
        if (restoredNodes.Count > 0)
        {
            foreach (var (key, edit) in unsaved)
            {
                if (
                    key.Type != Kind.Way
                    || restore.ContainsKey(key)
                    || edit.Before is not { } saved
                    || edit.After is not { } way
                    || !saved.Nodes.Any(restoredNodes.Contains)
                )
                    continue;
                bool Deleted(long id) => unsaved.TryGetValue(Key.N(id), out var node) && node.After == null;
                if (!saved.Nodes.Where(id => !Deleted(id)).SequenceEqual(way.Nodes))
                    continue;
                var updated = way with
                {
                    Nodes = saved.Nodes.Where(id => restoredNodes.Contains(id) || !Deleted(id)).ToArray(),
                };
                restore[key] = SameContent(saved, updated) ? saved : updated;
            }
        }

        // Plan all reference changes before touching the document.
        var removed = restore.Where(pair => Live(pair.Value) == null).Select(pair => pair.Key).ToHashSet();
        foreach (var parent in removed.SelectMany(Users).Distinct())
        {
            if (restore.ContainsKey(parent))
                continue;
            if (parent.Type != Kind.Way || Find(parent) is not { } way)
                throw new InvalidOperationException(
                    $"Revert {parent} first. It still references this object."
                );
            var ids = way.Nodes.Where(id => !removed.Contains(Key.N(id))).ToList();
            if (way.Closed && ids.Count > 0 && ids[0] != ids[^1])
                ids.Add(ids[0]);
            if (
                ids.Distinct().Count() < (way.Closed || (ids.Count > 0 && ids[0] == ids[^1]) ? 3 : 2)
                || ids.Zip(ids.Skip(1)).Any(p => p.First == p.Second)
            )
                throw new InvalidOperationException(
                    $"Revert {parent} as a group. Removing this vertex would leave an invalid way."
                );
            var updated = way with { Nodes = ids.ToArray() };
            // Removing an inserted vertex may also undo the way's only edit.
            var saved = unsaved.GetValueOrDefault(parent)?.Before;
            restore[parent] = SameContent(saved, updated) ? saved : updated;
        }
        foreach (var feature in restore.Values)
            if (
                Live(feature) is { } item
                && (
                    item.Nodes.Any(id => removed.Contains(Key.N(id)))
                    || item.Members?.Any(m => removed.Contains(m.Ref)) == true
                )
            )
                throw new InvalidOperationException(
                    $"The saved version of {item.Key} still uses this object."
                );

        Record(restore.Select(pair => new Edit(Stored(pair.Key), pair.Value)).ToList());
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
            var baseline = unsaved.TryGetValue(k, out var prior)
                ? prior.Before ?? prior.DeletedBefore
                : Stored(k);
            Track(k, baseline, f);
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

using System.Collections.Immutable;
using System.Text.Json;
using Avalonia;

namespace AtlasForge.Core;

/// <summary>One object's change. Read the non-null side for its key.</summary>
/// <param name="Before">Previous value, or null if newly added.</param>
/// <param name="After">Result, or null if removed. Change notifications can also carry a delete record.</param>
public record Edit(Feature? Before, Feature? After)
{
    // Unsaved changes expose deletions as missing features. Keep the export records for history.
    internal Feature? DeletedBefore { get; init; }
    internal Feature? DeletedAfter { get; init; }
}

/// <summary>A plugin's saved data. Check Version before reading a previous schema.</summary>
/// <param name="Version">Schema version supplied by the plugin.</param>
/// <param name="Json">Serialized content independent of the plugin assembly.</param>
public sealed record PluginValue(int Version, string Json)
{
    /// <summary>Read a new copy in the requested format.</summary>
    public T? Read<T>() => JsonSerializer.Deserialize<T>(Json);
}

internal record Step(
    Edit[] Edits,
    long From,
    long To,
    string? Origin,
    ImmutableDictionary<string, PluginValue> Before,
    ImmutableDictionary<string, PluginValue> After,
    ImmutableArray<string> Keys
);

/// <summary>The loaded map and its undo history. Access the editor's document on the UI thread. Use Editor.Commit to refresh the window after an edit.</summary>
public class Document
{
    readonly Dictionary<Key, Feature> items = new();
    readonly Dictionary<Key, Feature> removed = new();
    readonly Dictionary<Key, HashSet<Key>> parents = new();

    Func<Feature, bool?>? areaRule;
    Func<Feature, string?>? titleRule;
    Func<Feature, int?>? priorityRule;

    internal int AreaPriority(Feature feature) => priorityRule?.Invoke(feature) ?? 0;

    /// <summary>Resolve area classification for closed ways. Open ways cannot be filled.</summary>
    public bool IsArea(Feature feature)
    {
        if (!feature.Closed)
            return false;
        if (areaRule?.Invoke(feature) is { } result)
            return result;
        if (!Osm.IsArea(feature))
            return false;
        // Bare rings, including the default area=yes from the drawing tool, belong to
        // the parent fill. A separately mapped feature such as a pond keeps its fill.
        if (feature.Tags.Keys.Any(k => k != "area"))
            return true;
        return !Users(feature.Key)
            .Any(k => k.Type == Kind.Relation && Find(k)?.Get("type") is "multipolygon" or "boundary");
    }

    /// <summary>Use the first matching title rule or the standard OSM description.</summary>
    public string Title(Feature feature) =>
        titleRule?.Invoke(feature) ?? Osm.Describe(feature, IsArea(feature));

    /// <summary>Install document-specific rules. Return null for the default. In an editor use PluginBuilder instead.</summary>
    public void SetFeatureRules(
        Func<Feature, bool?>? area,
        Func<Feature, string?>? title,
        Func<Feature, int?>? areaPriority = null
    )
    {
        CheckWritable();
        var rebuild = areaRule != null || area != null || priorityRule != null || areaPriority != null;
        priorityRule = areaPriority;
        areaRule = area;
        titleRule = title;
        if (rebuild)
            foreach (var key in Items.Keys)
                if (key.Type == Kind.Way || (key.Type == Kind.Node && WayUses(key.Id) > 1))
                    Index.Update(key, this);
    }

    /// <summary>Map geometry for hit testing, box selection and drawing.</summary>
    public SpatialIndex Index { get; } = new();

    /// <summary>Live objects by key. This view changes when the document changes.</summary>
    public IReadOnlyDictionary<Key, Feature> Items { get; }

    /// <summary>Deletion records kept for file export. Find only returns live objects.</summary>
    public IReadOnlyDictionary<Key, Feature> Removed { get; }

    /// <summary>Create an empty map. Use Merge to populate it from a file or download.</summary>
    public Document()
    {
        Items = items.AsReadOnly();
        Removed = removed.AsReadOnly();
    }

    /// <summary>Number of steps available to undo.</summary>
    public int UndoCount => undo.Count;

    /// <summary>Number of steps available to redo.</summary>
    public int RedoCount => redo.Count;

    /// <summary>Increases on edits, history operations and merges, including after undo.</summary>
    public long Revision { get; private set; }

    /// <summary>Fires synchronously after a batch changes the map. Schedule follow-up edits after the callback returns.</summary>
    public event Action<DocumentChange>? Changed;
    bool notifying;

    void CheckWritable()
    {
        if (notifying)
            throw new InvalidOperationException("Schedule edits after change notification.");
    }

    readonly record struct Impact(HashSet<Key> Keys, Rect? Bounds);

    void Publish(
        ChangeKind kind,
        IEnumerable<Edit> edits,
        Impact impact,
        string? origin = null,
        ImmutableArray<string> keys = default
    )
    {
        Revision++;
        if (Changed == null)
            return;
        var change = new DocumentChange(kind, Revision, [.. edits], origin)
        {
            AffectedKeys = [.. impact.Keys],
            Bounds = impact.Bounds,
            PluginKeys = keys.IsDefault ? [] : keys,
        };
        notifying = true;
        try
        {
            Changed(change);
        }
        finally
        {
            notifying = false;
        }
    }

    /// <summary>Start a group of changes to apply as a single undo step.</summary>
    /// <param name="origin">Optional plugin ID reported on the change and later undo or redo.</param>
    public EditTransaction BeginTransaction(string? origin = null) => new(this, origin);

    readonly Stack<Step> undo = new();
    readonly Stack<Step> redo = new();
    long next = -1;
    long nextState;

    /// <summary>Identifies the current position in edit history. Undo can restore an earlier value. Use Revision to detect stale work.</summary>
    public long State { get; private set; }
    readonly Dictionary<Key, Edit> unsaved = new();

    /// <summary>Number of objects queued for change export, including deletions. A full save keeps this queue.</summary>
    public int Changes { get; private set; }

    /// <summary>True when live content differs from the last full save or initial load.</summary>
    public bool Dirty =>
        unsaved.Count != 0
        || (
            saved != PluginState
            && (saved.Count != PluginState.Count || saved.Any(pair => !PluginState.Contains(pair)))
        );
    ImmutableDictionary<string, PluginValue> saved = ImmutableDictionary<string, PluginValue>.Empty;

    /// <summary>Immutable snapshot keyed by plugin-defined names. Capture this together with the map before saving.</summary>
    public ImmutableDictionary<string, PluginValue> PluginState { get; private set; } =
        ImmutableDictionary<string, PluginValue>.Empty;

    /// <summary>Read the optional companion file while opening a map, before making any edits.</summary>
    public void LoadPluginState(string mapPath)
    {
        CheckWritable();
        if (undo.Count + redo.Count != 0)
            throw new InvalidOperationException("Load plugin data before editing.");
        var path = mapPath + ".atlasforge.json";
        if (!File.Exists(path))
            return;
        var state = JsonSerializer.Deserialize<ImmutableDictionary<string, PluginValue>>(
            File.ReadAllText(path)
        ) ?? throw new InvalidDataException("Invalid plugin data.");
        foreach (var (key, value) in state)
        {
            if (string.IsNullOrWhiteSpace(key) || value is not { Version: > 0, Json: not null })
                throw new InvalidDataException("Invalid plugin data.");
            using var json = JsonDocument.Parse(value.Json);
        }
        saved = PluginState = state;
    }

    /// <summary>Write the companion file for a full map save. Unknown plugin entries are retained.</summary>
    public static void SavePluginState(string mapPath, ImmutableDictionary<string, PluginValue> snapshot)
    {
        var path = mapPath + ".atlasforge.json";
        if (snapshot.Count == 0 && !File.Exists(path))
            return;
        var temp = path + "." + Guid.NewGuid();
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot));
            File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>Net map edits since loading or saving. A missing side means creation or deletion.</summary>
    public IReadOnlyCollection<Edit> UnsavedChanges => unsaved.Values;

    /// <summary>Use the edits captured alongside a successful full snapshot as the new baseline.</summary>
    /// <param name="snapshotChanges">Copy UnsavedChanges to an array when taking the full snapshot. Call only after writing that snapshot successfully.</param>
    /// <param name="pluginSnapshot">State written to the companion file. Omit when saving only map objects.</param>
    public void MarkSaved(
        Edit[] snapshotChanges,
        ImmutableDictionary<string, PluginValue>? pluginSnapshot = null
    )
    {
        if (pluginSnapshot != null)
            saved = pluginSnapshot;
        // Only these keys changed baseline. Edits made while writing the file still count.
        foreach (var edit in snapshotChanges)
        {
            var key = (edit.After ?? edit.Before!).Key;
            Track(key, edit.After ?? edit.DeletedAfter, Stored(key));
        }
    }

    Feature? Stored(Key key) => Find(key) ?? removed.GetValueOrDefault(key);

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
            && a.Nodes.AsSpan().SequenceEqual(b.Nodes.AsSpan())
            && a.Members.AsSpan().SequenceEqual(b.Members.AsSpan())
            && a.Tags.Count == b.Tags.Count
            && a.Tags.All(pair => b.Tags.GetValueOrDefault(pair.Key) == pair.Value)
        );

    /// <summary>Reserve a negative ID for a new local object in this document.</summary>
    public long Allocate() => next--;

    /// <summary>Classify the feature as point, vertex, line, area or relation using its tags and loaded parents.</summary>
    public string Geometry(Feature f) =>
        Osm.Geometry(f, f.Key.Type == Kind.Node && Users(f.Key).Any(k => k.Type == Kind.Way), IsArea(f));

    /// <summary>Look up a live feature. Returns null for deleted or unloaded objects.</summary>
    public Feature? Find(Key key) => items.GetValueOrDefault(key);

    /// <summary>Enumerate loaded parent ways and relations that refer to this key. Copy the keys before editing.</summary>
    /// <param name="k">Key of a child, for example Key.N(nodeId). Results only include parents in the current document.</param>
    public IEnumerable<Key> Users(Key k)
    {
        if (parents.TryGetValue(k, out var set))
            foreach (var key in set)
                yield return key;
    }

    readonly Dictionary<long, int> wayUses = new();

    internal int WayUses(long id) => wayUses.GetValueOrDefault(id);

    internal bool HoverOnly(Key key, int uses)
    {
        if (uses <= 1)
            return uses == 1;
        int areas = 0;
        foreach (var parent in parents[key])
        {
            if (parent.Type != Kind.Way)
                continue;
            if (!IsArea(items[parent]))
                return false;
            areas++;
        }
        // More visits than distinct areas means a boundary revisits this node.
        return areas == uses;
    }

    /// <summary>Prepare a new node at a projected map position. Commit it to add it to the document.</summary>
    /// <param name="pt">A world position such as editor.Camera.World(editor.Mouse). Coordinates are clamped to the map.</param>
    public Feature Node(Point pt) => new(Key.N(Allocate()), 0, Mercator.Clamp(pt), [], null);

    /// <summary>Prepare a new way without inserting it.</summary>
    /// <param name="ids">Node IDs in drawing order. Repeat the first ID at the end for a closed way.</param>
    /// <param name="area">Set the area=yes tag. This does not close the outline for you.</param>
    public Feature Way(long[] ids, bool area) =>
        new(new(Kind.Way, Allocate()), 0, default, ids, area ? new() { { "area", "yes" } } : null);

    readonly HashSet<Key> vertexChanges = new();
    readonly HashSet<Key> boundaryChanges = new();

    void Link(Feature item, bool attach)
    {
        void Register(Key k)
        {
            if (attach)
            {
                if (!parents.TryGetValue(k, out var set))
                    parents[k] = set = new();
                set.Add(item.Key);
            }
            else if (parents.TryGetValue(k, out var set) && set.Remove(item.Key) && set.Count == 0)
                parents.Remove(k);
        }
        // The closing reference is the same corner, not a second visit.
        int count = item.Nodes.Length - (item.Closed ? 1 : 0);
        for (int i = 0; i < count; i++)
        {
            var id = item.Nodes[i];
            var key = Key.N(id);
            Register(key);
            int uses = WayUses(id) + (attach ? 1 : -1);
            if (uses == 0)
                wayUses.Remove(id);
            else
                wayUses[id] = uses;
            if (Index.Shapes.ContainsKey(key))
                vertexChanges.Add(key);
        }
        foreach (var m in item.Members)
        {
            Register(m.Ref);
            if (m.Ref.Type == Kind.Way && item.Get("type") is "multipolygon" or "boundary")
                boundaryChanges.Add(m.Ref);
        }
    }

    /// <summary>Add previously unseen objects without creating an undo step. Existing and locally deleted keys are skipped.</summary>
    /// <param name="incoming">Objects from a file or download. Use an edit transaction for changes that need undo.</param>
    public void Merge(IEnumerable<Feature> incoming)
    {
        CheckWritable();
        var added = new List<Key>();
        foreach (var f in incoming)
        {
            if (items.ContainsKey(f.Key) || removed.ContainsKey(f.Key))
                continue;
            if (f.Key.Id <= next)
                next = f.Key.Id - 1;
            if (f.Action != null)
                Changes++;
            if (f.Action == "delete")
            {
                removed.Add(f.Key, f);
                added.Add(f.Key);
                continue;
            }
            items.Add(f.Key, f);
            Link(f, true);
            added.Add(f.Key);
        }
        var impact = Refresh(added);
        if (added.Count > 0)
            Publish(ChangeKind.Merge, added.Select(key => new Edit(null, Stored(key))), impact);
    }

    Impact Refresh(IEnumerable<Key> keys)
    {
        var affected = new HashSet<Key>(keys);
        affected.UnionWith(boundaryChanges);
        // A relation alone can change a bare ring's fill and the visibility of its shared vertices.
        foreach (var way in boundaryChanges)
            if (Find(way) is { } ring && ring.Closed)
                foreach (var id in ring.Nodes)
                    if (WayUses(id) > 1 && Index.Shapes.ContainsKey(Key.N(id)))
                        vertexChanges.Add(Key.N(id));
        boundaryChanges.Clear();
        foreach (var k in affected.ToArray())
            if (k.Type == Kind.Node && parents.TryGetValue(k, out var ways))
                affected.UnionWith(ways);
        foreach (var key in vertexChanges)
        {
            var shape = Index.Shapes[key];
            int uses = WayUses(key.Id);
            if (shape.WayUses != uses || shape.HoverOnly != HoverOnly(key, uses))
                affected.Add(key);
        }
        vertexChanges.Clear();
        Rect? bounds = null;
        void Include(Key key)
        {
            if (Changed == null || !Index.Shapes.TryGetValue(key, out var shape))
                return;
            var box = shape.Box;
            // Zero-width node and axis-aligned way bounds still contribute their endpoints.
            bounds = bounds is { } prior
                ? new Rect(
                    new Point(Math.Min(prior.Left, box.Left), Math.Min(prior.Top, box.Top)),
                    new Point(Math.Max(prior.Right, box.Right), Math.Max(prior.Bottom, box.Bottom))
                )
                : box;
        }
        foreach (var k in affected)
        {
            if (k.Type == Kind.Relation)
                continue;
            Include(k);
            Index.Update(k, this);
            Include(k);
        }
        return new Impact(affected, bounds);
    }

    /// <summary>Record one undo step. In a window prefer Editor.Commit so the map and selection also refresh.</summary>
    /// <param name="updates">New or replacement features, once per key.</param>
    /// <param name="delete">Optional current feature to remove. Update any parents in the same step.</param>
    /// <param name="origin">Optional plugin ID for change listeners.</param>
    public void Commit(IEnumerable<Feature> updates, Feature? delete = null, string? origin = null) =>
        CommitBatch(updates, delete == null ? [] : [delete], origin);

    /// <summary>Apply changes together, checking references against the resulting document.</summary>
    /// <param name="updates">New or replacement objects, once per key.</param>
    /// <param name="deletions">Current objects to remove. Keep their keys out of updates.</param>
    /// <param name="origin">Optional plugin ID for the change and its undo history.</param>
    /// <param name="expectedRevision">Reject the edit if the document changed since this revision.</param>
    public void CommitBatch(
        IEnumerable<Feature> updates,
        IEnumerable<Feature> deletions,
        string? origin = null,
        long? expectedRevision = null
    ) => CommitBatch(updates, deletions, origin, expectedRevision, null);

    internal void CommitBatch(
        IEnumerable<Feature> updates,
        IEnumerable<Feature> deletions,
        string? origin,
        long? expectedRevision,
        Dictionary<string, PluginValue?>? state
    )
    {
        CheckWritable();
        var start = expectedRevision ?? Revision;
        var edits = updates
            .Select(f => new Edit(Find(f.Key), f with { Action = f.Key.Id < 0 ? "create" : "modify" }))
            .ToList();
        var removed = deletions.ToDictionary(f => f.Key);
        var changed = edits.ToDictionary(e => e.After!.Key, e => e.After!);
        if (start != Revision)
            throw new InvalidOperationException("The document changed. Recompute the edit.");
        foreach (var f in changed.Values)
        {
            var prior = Find(f.Key);
            if (
                Removed.ContainsKey(f.Key)
                || !Enum.IsDefined(f.Key.Type)
                || f.Nodes.IsDefault
                || f.Members.IsDefault
                || f.Key.Type != Kind.Way && f.Nodes.Length != 0
                || f.Key.Type != Kind.Relation && f.Members.Length != 0
                || f.Key.Type == Kind.Node && !double.IsFinite(f.Position.X + f.Position.Y)
                || f.Key.Type == Kind.Way && f.Nodes.Length < 2
                || f.Tags.Any(t => string.IsNullOrWhiteSpace(t.Key) || t.Value == null)
                || f.Members.Any(m => m == null || m.Role == null)
            )
                throw new InvalidOperationException($"Invalid feature {f.Key}.");
            // Extracts can contain unresolved references. Preserve those already present.
            bool Missing(Key key) => !changed.ContainsKey(key) && !items.ContainsKey(key);
            if (
                f.Nodes.Any(id => Missing(Key.N(id)) && prior?.Nodes.Contains(id) != true)
                || f.Members.Any(m => Missing(m.Ref) && prior?.Members.Any(old => old.Ref == m.Ref) != true)
            )
                throw new InvalidOperationException($"Missing reference in {f.Key}.");
        }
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
                || f.Members.Any(m => removed.ContainsKey(m.Ref))
            )
        )
            throw new InvalidOperationException("This object is still referenced.");
        Record(edits, ChangeKind.Commit, origin, state);
    }

    void Record(
        List<Edit> edits,
        ChangeKind kind,
        string? origin = null,
        Dictionary<string, PluginValue?>? state = null
    )
    {
        var after = PluginState;
        var keys = ImmutableArray.CreateBuilder<string>();
        if (state != null)
            foreach (var (key, value) in state)
            {
                if (PluginState.GetValueOrDefault(key) == value)
                    continue;
                keys.Add(key);
                after = value == null ? after.Remove(key) : after.SetItem(key, value);
            }
        if (edits.Count == 0 && keys.Count == 0)
            return;
        var step = new Step(
            edits.ToArray(),
            State,
            ++nextState,
            origin,
            PluginState,
            after,
            keys.ToImmutable()
        );
        var impact = Apply(step, true);
        undo.Push(step);
        redo.Clear();
        Publish(kind, step.Edits, impact, origin, step.Keys);
    }

    /// <summary>Restore unsaved objects to their saved state together in one undoable step.</summary>
    /// <param name="keys">Unsaved objects to restore. Related objects may also need restoring.</param>
    /// <param name="origin">Optional plugin ID for change listeners.</param>
    /// <exception cref="InvalidOperationException">A reference prevents restoring this group safely.</exception>
    public void Revert(IEnumerable<Key> keys, string? origin = null)
    {
        CheckWritable();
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
            foreach (var member in original.Members)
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
                    Nodes = [.. saved.Nodes.Where(id => restoredNodes.Contains(id) || !Deleted(id))],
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
            var updated = way with { Nodes = [.. ids] };
            // Removing an inserted vertex may also undo the way's only edit.
            var saved = unsaved.GetValueOrDefault(parent)?.Before;
            restore[parent] = SameContent(saved, updated) ? saved : updated;
        }
        foreach (var feature in restore.Values)
            if (
                Live(feature) is { } item
                && (
                    item.Nodes.Any(id => removed.Contains(Key.N(id)))
                    || item.Members.Any(m => removed.Contains(m.Ref))
                )
            )
                throw new InvalidOperationException(
                    $"The saved version of {item.Key} still uses this object."
                );

        Record(
            restore.Select(pair => new Edit(Stored(pair.Key), pair.Value)).ToList(),
            ChangeKind.Revert,
            origin
        );
    }

    /// <summary>Undo one step when forward is false or redo one when true. Does nothing if the corresponding stack is empty.</summary>
    /// <param name="forward">True to redo, false to undo. Refresh the window after a direct history change.</param>
    public void History(bool forward)
    {
        CheckWritable();
        if (!(forward ? redo : undo).TryPop(out var step))
            return;
        var impact = Apply(step, forward);
        (forward ? undo : redo).Push(step);
        Publish(
            forward ? ChangeKind.Redo : ChangeKind.Undo,
            forward ? step.Edits : step.Edits.Select(e => new Edit(e.After, e.Before)),
            impact,
            step.Origin,
            step.Keys
        );
    }

    Impact Apply(Step step, bool forward)
    {
        var changed = new List<Key>();
        foreach (var e in step.Edits)
        {
            var k = (e.Before ?? e.After)!.Key;
            if (k.Id <= next)
                next = k.Id - 1;
            var f = forward ? e.After : e.Before;
            var baseline = unsaved.TryGetValue(k, out var prior)
                ? prior.Before ?? prior.DeletedBefore
                : Stored(k);
            Track(k, baseline, f);
            if (items.Remove(k, out var old))
            {
                Link(old, false);
                if (old.Action != null)
                    Changes--;
            }
            if (removed.Remove(k))
                Changes--;
            if (f != null)
            {
                if (f.Action == "delete")
                    removed[k] = f;
                else
                {
                    items[k] = f;
                    Link(f, true);
                }
                if (f.Action != null)
                    Changes++;
            }
            changed.Add(k);
        }
        PluginState = forward ? step.After : step.Before;
        State = forward ? step.To : step.From;
        return Refresh(changed);
    }

    /// <summary>Copy immutable feature references for saving. Both modes include deletion records.</summary>
    /// <param name="diff">True for just the export queue, false for the whole map.</param>
    public Feature[] Snapshot(bool diff) =>
        items.Values.Where(f => !diff || f.Action != null).Concat(removed.Values).ToArray();
}

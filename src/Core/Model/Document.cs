using System.Diagnostics;
using System.Runtime.InteropServices;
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

internal record Step(Edit[] Edits, long From, long To, string? Origin);

/// <summary>The loaded map and its undo history. Access the editor's document on the UI thread. Use Editor.Commit to refresh the window after an edit.</summary>
public class Document
{
    readonly Dictionary<Key, Feature> items = new();
    readonly Dictionary<Key, Feature> pending = new();
    readonly Dictionary<Key, Feature> removed = new();

    readonly ParentIndex parents = new();

    Func<Feature, bool?>? areaRule;
    Func<Feature, string?>? titleRule;
    Func<Feature, int?>? priorityRule;
    Func<Feature, Shape?>? relationRule;

    internal Shape? RelationShape(Feature feature) => relationRule?.Invoke(feature);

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
        if (feature.Tags.Count > 1 || (feature.Tags.Count == 1 && !feature.Tags.ContainsKey("area")))
            return true;
        return !Users(feature.Key)
            .Any(k => k.Type == Kind.Relation && Find(k)?.Get("type") is "multipolygon" or "boundary");
    }

    /// <summary>Use the first matching title rule or the standard OSM description.</summary>
    public string Title(Feature feature) =>
        titleRule?.Invoke(feature) ?? Osm.Describe(feature, IsArea(feature));

    /// <summary>Install document-specific rules. Return null for the default. Throwing rules are logged and defer to the default. In an editor use PluginBuilder instead.</summary>
    public void SetFeatureRules(
        Func<Feature, bool?>? area,
        Func<Feature, string?>? title,
        Func<Feature, int?>? areaPriority = null,
        Func<Feature, Shape?>? relation = null
    )
    {
        CheckWritable();
        bool classify = areaRule != null || area != null;
        bool rebuild = classify || priorityRule != null || areaPriority != null;
        var rebuildRelations = relationRule != null || relation != null;
        relationRule = Guard(relation);
        priorityRule = Guard(areaPriority);
        areaRule = Guard(area);
        titleRule = Guard(title);
        if (!rebuild && !rebuildRelations)
            return;
        var relations = new HashSet<Key>();
        foreach (var key in items.Keys)
        {
            if (
                rebuild
                && (key.Type == Kind.Way || (classify && key.Type == Kind.Node && WayUses(key.Id) > 1))
            )
                Index.Reclassify(key, this);
            if (rebuildRelations && key.Type == Kind.Relation)
                relations.Add(key);
        }
        foreach (var key in RelationOrder(relations))
            Index.Update(key, this);
    }

    // A headless rule can fail while indexes are being rebuilt, after data has changed.
    Func<Feature, T>? Guard<T>(Func<Feature, T>? rule)
    {
        if (rule == null)
            return null;
        return feature =>
        {
            ruleDepth++;
            try
            {
                return rule(feature);
            }
            catch (Exception error)
            {
                Trace.TraceError($"Rule {rule.Method.Name} failed for {feature.Key}: {error}");
                return default!;
            }
            finally
            {
                ruleDepth--;
            }
        };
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

    /// <summary>Fires synchronously after a batch changes the map. Observer errors are logged and do not interrupt other listeners. Schedule follow-up edits after the callback returns.</summary>
    public event Action<DocumentChange>? Changed;
    bool notifying;
    int ruleDepth;

    void CheckWritable()
    {
        if (notifying)
            throw new InvalidOperationException("Schedule edits after change notification.");
        if (ruleDepth != 0)
            throw new InvalidOperationException("Document rules cannot edit the document.");
    }

    readonly record struct Impact(IReadOnlyCollection<Key> Keys, Rect? Bounds);

    void Publish(ChangeKind kind, IEnumerable<Edit> edits, Impact impact, string? origin = null)
    {
        Revision++;
        if (Changed == null)
            return;
        var change = new DocumentChange(kind, Revision, [.. edits], origin)
        {
            AffectedKeys = [.. impact.Keys],
            Bounds = impact.Bounds,
        };
        notifying = true;
        try
        {
            foreach (var observer in Delegate.EnumerateInvocationList(Changed))
                try
                {
                    observer(change);
                }
                catch (Exception error)
                {
                    Trace.TraceError(
                        $"Document observer {observer.Method.Name} failed at revision {Revision}: {error}"
                    );
                }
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

    // A workspace save advances the review baseline, never the published OSM baseline.
    // Imported modifications have no known published value and must stay queued.
    readonly Dictionary<Key, Feature> originals = new();

    /// <summary>Number of objects queued for change export, including deletions. A full save keeps this queue.</summary>
    public int Changes => pending.Count + removed.Count;

    /// <summary>True when live content differs from the last full save or initial load.</summary>
    public bool Dirty => unsaved.Count != 0;

    /// <summary>Net map edits since loading or saving. A missing side means creation or deletion.</summary>
    public IReadOnlyCollection<Edit> UnsavedChanges => unsaved.Values;

    /// <summary>Use the edits captured alongside a successful full snapshot as the new baseline.</summary>
    /// <param name="snapshotChanges">Copy UnsavedChanges to an array when taking the full snapshot. Call only after writing that snapshot successfully.</param>
    public void MarkSaved(Edit[] snapshotChanges)
    {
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
    public IEnumerable<Key> Users(Key k) => parents.Users(k);

    /// <summary>True when at least two distinct loaded ways use this node. Repeat visits by one way count once.</summary>
    public bool IsJunction(Key node) => parents.IsJunction(node);

    internal int WayUses(long id) => parents.WayUses(id);

    internal bool HoverOnly(Key key, int uses) => parents.HoverOnly(key, uses, this);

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
        // The closing reference is the same corner, not a second visit.
        int count = item.Nodes.Length - (item.Closed ? 1 : 0);
        for (int i = 0; i < count; i++)
        {
            var key = Key.N(item.Nodes[i]);
            parents.Update(key, item.Key, attach, vertex: true);
            if (Index.Shapes.ContainsKey(key))
                vertexChanges.Add(key);
        }
        foreach (var m in item.Members)
        {
            parents.Update(m.Ref, item.Key, attach);
            if (m.Ref.Type == Kind.Way && item.Get("type") is "multipolygon" or "boundary")
                boundaryChanges.Add(m.Ref);
        }
    }

    /// <summary>Add previously unseen objects without creating an undo step. Existing and locally deleted keys are skipped.</summary>
    /// <param name="incoming">Objects from a file or download. Use an edit transaction for changes that need undo.</param>
    public void Merge(IEnumerable<Feature> incoming)
    {
        CheckWritable();
        // Materialize lazy inputs before any state changes. File readers and download
        // batches already own contiguous storage, so avoid copying those again.
        ReadOnlySpan<Feature> batch = incoming switch
        {
            Feature[] array => array,
            List<Feature> list => CollectionsMarshal.AsSpan(list),
            _ => incoming.ToArray(),
        };
        foreach (var f in batch)
        {
            ArgumentNullException.ThrowIfNull(f);
            if (f.Nodes.IsDefault || f.Members.IsDefault)
                throw new InvalidDataException($"Invalid node or member list on {f.Key}.");
            foreach (var member in f.Members)
                if (member == null)
                    throw new InvalidDataException($"Missing relation member on {f.Key}.");
        }

        bool initialImport = Revision == 0 && Changed == null;
        if (initialImport)
            items.EnsureCapacity(batch.Length);
        var added = initialImport ? null : new List<Key>();
        foreach (var f in batch)
        {
            if (items.ContainsKey(f.Key) || removed.ContainsKey(f.Key))
                continue;
            if (f.Key.Id <= next)
                next = f.Key.Id - 1;
            added?.Add(f.Key);
            if (f.Action == "delete")
            {
                removed.Add(f.Key, f);
                continue;
            }
            if (f.Action != null)
                pending.Add(f.Key, f);
            items.Add(f.Key, f);
            Link(f, true);
        }
        if (added == null)
        {
            if (items.Count != 0 || removed.Count != 0)
            {
                IndexInitialFeatures();
                Revision++;
            }
            return;
        }
        if (added.Count == 0)
            return;
        Publish(ChangeKind.Merge, added.Select(key => new Edit(null, Stored(key))), Refresh(added));
    }

    // A fresh import already lists every parent and vertex exactly once.
    // Without change listeners we can skip the impact set and bounding box.
    void IndexInitialFeatures()
    {
        boundaryChanges.Clear();
        // Match the feature table's growth room without resizing the shape
        // table repeatedly or doubling it on the next small download.
        Index.ReserveShapes(items.Capacity);
        var relations = new HashSet<Key>();
        foreach (var key in items.Keys)
            if (key.Type != Kind.Relation)
                Index.Update(key, this);
            else if (relationRule != null)
                relations.Add(key);
        foreach (var key in RelationOrder(relations))
            Index.Update(key, this);
    }

    HashSet<Key> AffectedKeys(List<Key> keys)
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
        // Only ways can be added by boundaryChanges. All changed nodes are in the original list.
        foreach (var k in keys)
            if (k.Type == Kind.Node)
                parents.IncludeParents(k, affected);
        foreach (var key in vertexChanges)
        {
            var shape = Index.Shapes[key];
            int uses = WayUses(key.Id);
            if (shape.WayUses != uses || shape.HoverOnly != HoverOnly(key, uses))
                affected.Add(key);
        }
        vertexChanges.Clear();
        return affected;
    }

    // Walk up from changed members, then reverse the finish order so a parent
    // sees its children's rebuilt geometry. Process cycles once without recursion.
    IEnumerable<Key> RelationOrder(HashSet<Key> roots)
    {
        if (roots.Count == 0 || !roots.Any(parents.HasParents))
            return roots;
        var visited = new HashSet<Key>();
        var order = new Stack<Key>();
        var pending = new Stack<(Key Key, bool Finished)>();
        foreach (var root in roots)
        {
            pending.Push((root, false));
            while (pending.TryPop(out var step))
            {
                if (step.Finished)
                    order.Push(step.Key);
                else if (visited.Add(step.Key))
                {
                    pending.Push((step.Key, true));
                    foreach (var parent in Users(step.Key))
                        if (parent.Type == Kind.Relation)
                            pending.Push((parent, false));
                }
            }
        }
        return order;
    }

    Impact Refresh(List<Key> keys)
    {
        var affected = AffectedKeys(keys);
        Rect? bounds = null;
        void Include(Key key)
        {
            var shapes = key.Type == Kind.Relation ? Index.RelationShapes : Index.Shapes;
            if (Changed == null || !shapes.TryGetValue(key, out var shape))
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
        void Update(Key key)
        {
            Include(key);
            Index.Update(key, this);
            Include(key);
        }
        var relations = new HashSet<Key>();
        foreach (var key in affected)
        {
            if (key.Type == Kind.Relation)
                relations.Add(key);
            else
            {
                Update(key);
                if (relationRule != null || Changed != null)
                    parents.IncludeParents(key, relations, Kind.Relation);
            }
        }
        foreach (var key in RelationOrder(relations))
        {
            affected.Add(key);
            if (relationRule != null)
                Update(key);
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
    )
    {
        CheckWritable();
        var start = expectedRevision ?? Revision;
        var edits = updates.Select(f => new Edit(Find(f.Key), f with { Action = null })).ToList();
        var removed = deletions.ToDictionary(f => f.Key);
        var changed = edits.ToDictionary(e => e.After!.Key, e => e.After!);
        if (start != Revision)
            throw new InvalidOperationException("The document changed. Recompute the edit.");
        foreach (var f in changed.Values)
        {
            ValidateFeature(f);
            ValidateReferences(f, changed);
        }
        foreach (var delete in removed.Values)
        {
            if (Find(delete.Key) != delete)
                throw new InvalidOperationException(
                    $"Cannot delete {delete.Key}. It has changed or is missing."
                );
            if (changed.ContainsKey(delete.Key))
                throw new InvalidOperationException(
                    $"Cannot update and delete {delete.Key} in the same batch."
                );
            edits.Add(new(delete, delete.Key.Id < 0 ? null : delete with { Action = "delete" }));
        }
        Record(edits, ChangeKind.Commit, origin);
    }

    void ValidateFeature(Feature f)
    {
        void Reject(string reason) =>
            throw new InvalidOperationException($"Invalid feature {f.Key}. {reason}");

        if (Removed.ContainsKey(f.Key))
            Reject("The feature has already been deleted.");
        if (!Enum.IsDefined(f.Key.Type))
            Reject("Unknown feature type.");
        if (f.Nodes.IsDefault || f.Members.IsDefault)
            Reject("Node and member lists must be initialized.");
        if (f.Key.Type != Kind.Way && f.Nodes.Length != 0)
            Reject("Only ways can contain nodes.");
        if (f.Key.Type != Kind.Relation && f.Members.Length != 0)
            Reject("Only relations can contain members.");
        if (f.Key.Type == Kind.Node && !double.IsFinite(f.Position.X + f.Position.Y))
            Reject("Invalid node coordinates.");
        if (f.Key.Type == Kind.Way && f.Nodes.Length < 2)
            Reject("A way needs at least two nodes.");
        if (f.Tags.Any(t => string.IsNullOrWhiteSpace(t.Key) || t.Value == null))
            Reject("Tags need a nonblank key and a non-null value.");
        if (f.Members.Any(m => m == null || m.Role == null))
            Reject("Missing relation member or role.");
    }

    void ValidateReferences(Feature f, Dictionary<Key, Feature> changed)
    {
        // Extracts can contain unresolved references. Preserve those already present.
        var prior = Find(f.Key);
        bool Missing(Key key) => !changed.ContainsKey(key) && !items.ContainsKey(key);
        foreach (var id in f.Nodes)
            if (Missing(Key.N(id)) && prior?.Nodes.Contains(id) != true)
                throw new InvalidOperationException($"Missing node {id} in {f.Key}.");
        foreach (var member in f.Members)
            if (Missing(member.Ref) && prior?.Members.Any(old => old.Ref == member.Ref) != true)
                throw new InvalidOperationException($"Missing member {member.Ref} in {f.Key}.");
    }

    // Downloads can introduce new parents between recording a step and replaying it.
    // Check the proposed result, including parents changed or removed in this same step.
    void CheckRemovals(IReadOnlyList<Edit> edits, bool forward)
    {
        Feature? Result(Edit edit) => Live(forward ? edit.After : edit.Before);
        if (!edits.Any(e => Result(e) == null))
            return;
        var result = edits.ToDictionary(e => (e.Before ?? e.After)!.Key, Result);
        bool Removing(Key key) => result.TryGetValue(key, out var value) && value == null;
        foreach (var (key, feature) in result)
        {
            if (feature == null)
            {
                foreach (var parent in Users(key))
                    if (!result.ContainsKey(parent))
                        throw new InvalidOperationException($"{parent} still references {key}.");
            }
            else if (
                feature.Nodes.Any(id => Removing(Key.N(id))) || feature.Members.Any(m => Removing(m.Ref))
            )
                throw new InvalidOperationException($"{key} still references an object being removed.");
        }
    }

    Edit ForExport(Edit edit)
    {
        if (edit.Before is { Action: null, Key.Id: > 0 } clean)
            originals.TryAdd(clean.Key, clean);
        if (Live(edit.After) is not { } feature)
            return edit;
        if (feature.Key.Id < 0)
            return edit with { After = feature with { Action = "create" } };
        var after =
            originals.TryGetValue(feature.Key, out var original) && SameContent(original, feature)
                ? original
                : feature with
                {
                    Action = "modify",
                };
        return edit with { After = after };
    }

    void Record(List<Edit> edits, ChangeKind kind, string? origin)
    {
        if (edits.Count == 0)
            return;
        CheckRemovals(edits, true);
        var step = new Step(edits.Select(ForExport).ToArray(), State, ++nextState, origin);
        var impact = Apply(step, true);
        undo.Push(step);
        redo.Clear();
        Publish(kind, step.Edits, impact, origin);
    }

    /// <summary>Restore unsaved objects to their saved state together in one undoable step.</summary>
    /// <param name="keys">Unsaved objects to restore. Related objects may also need restoring.</param>
    /// <param name="origin">Optional plugin ID for change listeners.</param>
    /// <exception cref="InvalidOperationException">A reference prevents restoring this group safely.</exception>
    public void Revert(IEnumerable<Key> keys, string? origin = null)
    {
        CheckWritable();
        var restore = CollectRestorations(keys);
        RestoreDeletedVertices(restore);
        RemoveInsertedVertices(restore);
        Record(
            restore.Select(pair => new Edit(Stored(pair.Key), pair.Value)).ToList(),
            ChangeKind.Revert,
            origin
        );
    }

    Dictionary<Key, Feature?> CollectRestorations(IEnumerable<Key> keys)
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
            foreach (var member in original.Members)
                if (Find(member.Ref) == null)
                    pending.Enqueue(member.Ref);
        }
        return restore;
    }

    void RestoreDeletedVertices(Dictionary<Key, Feature?> restore)
    {
        // Reinsert individually restored vertices when only deletions changed the node order.
        var restoredNodes = restore
            .Where(pair => pair.Key.Type == Kind.Node && pair.Value != null && Find(pair.Key) == null)
            .Select(pair => pair.Key.Id)
            .ToHashSet();
        if (restoredNodes.Count == 0)
            return;

        bool StillPresent(long id) => !unsaved.TryGetValue(Key.N(id), out var node) || node.After != null;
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
            // Only splice vertices back if the surviving nodes are in their original order.
            var surviving = saved.Nodes.Where(StillPresent);
            if (!surviving.SequenceEqual(way.Nodes))
                continue;
            var updated = way with
            {
                Nodes = [.. saved.Nodes.Where(id => restoredNodes.Contains(id) || StillPresent(id))],
            };
            restore[key] = SameContent(saved, updated) ? saved : updated;
        }
    }

    void RemoveInsertedVertices(Dictionary<Key, Feature?> restore)
    {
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
            var ring = way.Closed || (ids.Count > 0 && ids[0] == ids[^1]);
            var adjacentDuplicates = ids.Zip(ids.Skip(1)).Any(p => p.First == p.Second);
            if (ids.Distinct().Count() < (ring ? 3 : 2) || adjacentDuplicates)
                throw new InvalidOperationException(
                    $"Revert {parent} as a group. Removing this vertex would leave an invalid way."
                );
            var updated = way with { Nodes = [.. ids] };
            // Removing an inserted vertex may also undo the way's only edit.
            var saved = unsaved.GetValueOrDefault(parent)?.Before;
            restore[parent] = SameContent(saved, updated) ? saved : updated;
        }
    }

    /// <summary>Undo one step when forward is false or redo one when true. Does nothing if the corresponding stack is empty.</summary>
    /// <param name="forward">True to redo, false to undo. Refresh the window after a direct history change.</param>
    /// <exception cref="InvalidOperationException">A loaded parent prevents removal. Both history stacks remain unchanged.</exception>
    public void History(bool forward)
    {
        CheckWritable();
        var source = forward ? redo : undo;
        if (!source.TryPeek(out var step))
            return;
        CheckRemovals(step.Edits, forward);
        source.Pop();
        var impact = Apply(step, forward);
        (forward ? undo : redo).Push(step);
        Publish(
            forward ? ChangeKind.Redo : ChangeKind.Undo,
            forward ? step.Edits : step.Edits.Select(e => new Edit(e.After, e.Before)),
            impact,
            step.Origin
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
                    pending.Remove(k);
            }
            removed.Remove(k);
            if (f != null)
            {
                if (f.Action == "delete")
                    removed[k] = f;
                else
                {
                    items[k] = f;
                    Link(f, true);
                    if (f.Action != null)
                        pending[k] = f;
                }
            }
            changed.Add(k);
        }
        State = forward ? step.To : step.From;
        return Refresh(changed);
    }

    /// <summary>Copy immutable feature references for saving. Both modes include deletion records.</summary>
    /// <param name="diff">True for just the export queue, false for the whole map.</param>
    public Feature[] Snapshot(bool diff) => [.. (diff ? pending : items).Values, .. removed.Values];
}

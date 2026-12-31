using Avalonia;

namespace AtlasForge;

/// <summary>Stage a selection edit against one document revision and apply it in one undo step.</summary>
public abstract class SelectionEdit(Document document, IReadOnlyList<Key> keys, bool isPreview = false)
{
    /// <summary>Document the command was staged against.</summary>
    protected readonly Document doc = document;

    /// <summary>Selected feature keys in user order.</summary>
    public IReadOnlyList<Key> Keys { get; } = keys;

    /// <summary>Use temporary object IDs and prohibit committing a preview.</summary>
    protected readonly bool preview = isPreview;
    readonly long revision = document.Revision;

    /// <summary>Stage removal of a current feature.</summary>
    protected void Remove(Feature original) => removed[original.Key] = original;

    /// <summary>Check if the feature has already been updated in this edit.</summary>
    protected bool IsStaged(Key key) => updates.ContainsKey(key);

    // Previews must not consume IDs or change document history.
    long temporary = long.MinValue;

    /// <summary>Create a node within map bounds. Stage it with Put.</summary>
    protected Feature NewNode(Point point)
    {
        if (!double.IsFinite(point.X + point.Y) || Mercator.Clamp(point) != point)
            throw new InvalidOperationException("Keep the geometry inside the map.");
        return preview ? new(Key.N(temporary++), 0, point, [], null) : doc.Node(point);
    }

    /// <summary>Create an untagged way. Stage it with Put.</summary>
    protected Feature NewWay(long[] ids) =>
        preview ? new(new(Kind.Way, temporary++), 0, default, ids, null) : doc.Way(ids, false);

    /// <summary>True when the edit contains updates or removals.</summary>
    public bool HasChanges => updates.Count != 0 || removed.Count != 0;
    readonly Dictionary<Key, Feature> updates = new();
    readonly Dictionary<Key, Feature> removed = new();

    /// <summary>Keys to select after committing.</summary>
    public IReadOnlyList<Key> Focus { get; protected set; } = keys;

    /// <summary>Read a feature, preferring this edit’s staged version.</summary>
    protected Feature Get(Key key) =>
        updates.GetValueOrDefault(key)
        ?? doc.Find(key)
        ?? throw new InvalidOperationException("Some of the geometry is missing.");

    /// <summary>Read a node by ID, including staged replacements.</summary>
    protected Feature Node(long id) => Get(Key.N(id));

    /// <summary>Resolve the selection against the staged geometry.</summary>
    protected Feature[] Selected() => Keys.Select(Get).ToArray();

    /// <summary>Load the parent ways of a node.</summary>
    protected Feature[] Ways(Key node) =>
        doc.Users(node).Where(k => k.Type == Kind.Way).Select(Get).ToArray();

    /// <summary>Reject edits to a feature with relation parents.</summary>
    protected void Independent(Feature f)
    {
        if (doc.Users(f.Key).Any(k => k.Type == Kind.Relation))
            throw new InvalidOperationException(
                "Remove this feature from its parent relations before changing its topology."
            );
    }

    /// <summary>Stage a new or replacement feature.</summary>
    protected void Put(Feature f) => updates[f.Key] = f;

    /// <summary>Commit all changes in one step if the original revision is still current.</summary>
    public void Apply(string? origin = null)
    {
        if (preview)
            throw new InvalidOperationException("A preview cannot be committed.");
        doc.CommitBatch(updates.Values, removed.Values, origin, revision);
    }

    /// <summary>Get distinct vertices of selected nodes and ways.</summary>
    public Feature[] Nodes() =>
        Selected()
            .SelectMany(f => f.Key.Type == Kind.Node ? new[] { f } : f.Nodes.Select(Node))
            .DistinctBy(f => f.Key)
            .ToArray();

    /// <summary>Apply a transformation to the selected node positions.</summary>
    protected void Transform(Func<Point[], Point[]> transform)
    {
        var nodes = Nodes();
        Position(nodes, transform(nodes.Select(f => f.Position).ToArray()));
    }

    /// <summary>Stage valid changes to corresponding node positions.</summary>
    protected void Position(Feature[] nodes, Point[] positions)
    {
        for (int i = 0; i < nodes.Length; i++)
        {
            var p = positions[i];
            if (!double.IsFinite(p.X + p.Y) || Mercator.Clamp(p) != p)
                throw new InvalidOperationException("The edit would move a point outside the map.");
            if (Geometry.Length(nodes[i].Position - p) > 1e-8)
                Put(nodes[i] with { Position = p });
        }
    }

    /// <summary>Remove consecutive duplicates and preserve closure unless splitting.</summary>
    protected static long[] Valid(Feature way, IEnumerable<long> ids, bool splitting = false)
    {
        var result = new List<long>();
        foreach (var id in ids)
            if (result.Count == 0 || result[^1] != id)
                result.Add(id);
        if (!splitting && way.Closed && result.Count > 0 && result[^1] != result[0])
            result.Add(result[0]);
        if (result.Count < 2 || (result[0] == result[^1] && result.Distinct().Take(3).Count() < 3))
            throw new InvalidOperationException("This edit would leave an invalid way.");
        return result.ToArray();
    }

    /// <summary>Resolve each affected way once, even when it shares several selected nodes.</summary>
    protected IEnumerable<Feature> ParentWays(IEnumerable<Feature> nodes) =>
        nodes.SelectMany(n => doc.Users(n.Key)).Where(k => k.Type == Kind.Way).Distinct().Select(Get);

    /// <summary>Require and return one selected way.</summary>
    protected Feature SingleWay()
    {
        if (Keys.Count != 1 || Keys[0].Type != Kind.Way)
            throw new InvalidOperationException("Select one way.");
        return Get(Keys[0]);
    }

    /// <summary>Resolve a way to its staged node positions.</summary>
    protected Point[] Path(Feature way) => way.Nodes.Select(id => Node(id).Position).ToArray();

    /// <summary>Return the nearest point on the path and its one-based segment index.</summary>
    public static (int Index, Point Point, double Distance) Nearest(IReadOnlyList<Point> points, Point p)
    {
        var best = double.PositiveInfinity;
        int index = 0;
        Point foot = default;
        for (int i = 1; i < points.Count; i++)
        {
            var q = Shape.Closest(p, points[i - 1], points[i]);
            var d = Geometry.Length(p - q);
            if (d >= best)
                continue;
            best = d;
            foot = q;
            index = i;
        }
        return (index, foot, best);
    }

    /// <summary>Check map bounds, collapsed edges and ring validity.</summary>
    protected static void CheckPath(Point[] points, bool closed)
    {
        if (
            points.Length < (closed ? 4 : 2)
            || points.Any(p => !double.IsFinite(p.X + p.Y) || Mercator.Clamp(p) != p)
        )
            throw new InvalidOperationException("Keep the geometry inside the map.");
        for (int i = 1; i < points.Length; i++)
        {
            if (Geometry.Length(points[i] - points[i - 1]) < 1e-8)
                throw new InvalidOperationException("This would collapse an edge.");
        }
        if (closed)
        {
            if (points[0] != points[^1])
                throw new InvalidOperationException("Keep the boundary closed.");
            Osm.MultipolygonRoles([points]);
        }
    }

    /// <summary>True for tagged vertices or vertices used outside the way.</summary>
    protected bool Protected(Feature w, long id) =>
        Node(id).Tags.Count > 0 || doc.Users(Key.N(id)).Any(k => k != w.Key);

    /// <summary>Resolve the relation parents of a feature.</summary>
    protected Key[] Parents(Key key) => doc.Users(key).Where(k => k.Type == Kind.Relation).ToArray();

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

    /// <summary>Validate the relation against staged member geometry.</summary>
    protected void ValidateParent(Feature relation)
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

    /// <summary>Replace a split way in each supported parent relation.</summary>
    protected void UpdateSplitParents(Feature original, List<Feature> pieces)
    {
        foreach (var parent in Parents(original.Key))
        {
            var relation = Get(parent);
            var changed = Osm.SplitWayMembers(MemberGeometry(relation), relation, original, pieces);
            ValidateParent(changed);
            Put(changed);
        }
    }

    /// <summary>Remove unused vertices unless another feature or a tag requires them.</summary>
    protected void RetireVertices(Feature original, IEnumerable<long> retained)
    {
        foreach (var id in original.Nodes.Except(retained))
        {
            if (Protected(original, id))
                throw new InvalidOperationException($"Keep tagged or shared node {id} in the outline.");
            var n = Node(id);
            Remove(n);
        }
    }

    /// <summary>Create and stage a multipolygon from members and area tags.</summary>
    protected Key Multipolygon(List<Member> members, Dictionary<string, string> tags)
    {
        if (tags.ContainsKey("type"))
            throw new InvalidOperationException("Resolve the type tag before creating a multipolygon.");
        tags["type"] = "multipolygon";
        var key = new Key(Kind.Relation, preview ? temporary++ : doc.Allocate());
        Put(new(key, 0, default, [], tags, members.ToArray()));
        return key;
    }

    /// <summary>Merge the specified nodes into the first and retarget their ways.</summary>
    protected void MergeNodes(Feature[] nodes)
    {
        var keep = nodes[0];
        var ids = nodes.Select(n => n.Key.Id).ToHashSet();
        var tags = Osm.MergeTags(nodes);
        foreach (var w in ParentWays(nodes))
            Put(w with { Nodes = [.. Valid(w, w.Nodes.Select(id => ids.Contains(id) ? keep.Key.Id : id))] });
        Put(keep with { Tags = tags });
        foreach (var node in nodes.Skip(1))
            Remove(node);
        Focus = [keep.Key];
    }
}

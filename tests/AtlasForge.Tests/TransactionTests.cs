namespace AtlasForge.Tests;

public class TransactionTests
{
    [Fact]
    public void FailedImportCanBeRetriedWithoutLosingIndexOrRevision()
    {
        var doc = new Document();
        var node = new Feature(Key.N(-20), 0, new(15, 20), [], action: "create");
        var way = new Feature(new(Kind.Way, 1), 1, default, [-20, 2]);
        IEnumerable<Feature> Broken()
        {
            yield return node;
            yield return way;
            throw new InvalidDataException();
        }
        Assert.Throws<InvalidDataException>(() => doc.Merge(Broken()));
        Assert.Throws<InvalidDataException>(() => doc.Merge([node, way with { Nodes = default }]));
        Assert.Empty(doc.Items);
        Assert.Empty(doc.Users(node.Key));
        Assert.Empty(doc.Snapshot(true));
        Assert.Equal(0, doc.Revision);
        Assert.Equal(-1, doc.Allocate());
        doc.Merge([node, way, new(Key.N(2), 1, new(20, 20), [])]);
        Assert.Equal(1, doc.Revision);
        Assert.Equal(3, doc.Index.Shapes.Count);
        Assert.Equal(way.Key, Assert.Single(doc.Users(node.Key)));
        Assert.Equal(-21, doc.Allocate());
    }

    [Fact]
    public void FailedObserverDoesNotInterruptCommitOrHistory()
    {
        var doc = new Document();
        var changes = new List<DocumentChange>();
        doc.Changed += _ => throw new InvalidOperationException("Failed observer");
        doc.Changed += changes.Add;
        var node = doc.Node(new(1, 2));
        var transaction = doc.BeginTransaction();
        transaction.Put(node);
        transaction.Commit();
        Assert.Throws<InvalidOperationException>(transaction.Commit);
        Assert.Equal(1, doc.UndoCount);
        doc.History(false);
        Assert.Empty(doc.Items);
        doc.History(true);
        Assert.Contains(node.Key, doc.Index.Shapes);
        Assert.Equal(
            new[] { ChangeKind.Commit, ChangeKind.Undo, ChangeKind.Redo },
            changes.Select(c => c.Kind)
        );
    }

    [Fact]
    public void NestedRelationUpdatesFollowMembersAndCoverOldAndNewGeometry()
    {
        var doc = new Document();
        var a = new Feature(Key.N(1), 1, new(10, 10), []);
        var b = new Feature(Key.N(2), 1, new(20, 10), []);
        var way = doc.Way([1, 2], false);
        var child = new Feature(new(Kind.Relation, 1), 1, default, [], members: [new(way.Key, "")]);
        var parent = new Feature(new(Kind.Relation, 2), 1, default, [], members: [new(child.Key, "")]);
        doc.Merge([parent, child, way, a, b]);
        doc.SetFeatureRules(null, null, relation: relation =>
        {
            var member = relation.Members[0].Ref;
            var shapes = member.Type == Kind.Way ? doc.Index.Shapes : doc.Index.RelationShapes;
            return shapes.TryGetValue(member, out var shape)
                ? new Shape(relation, shape.Points, shape.Box.Inflate(1))
                : null;
        });
        Assert.Equal(new Rect(8, 8, 14, 4), doc.Index.RelationShapes[parent.Key].Box);
        var changes = new List<DocumentChange>();
        doc.Changed += changes.Add;
        doc.Commit([a with { Position = new(15, 18) }]);
        var movement = Assert.Single(changes);
        Assert.Contains(child.Key, movement.AffectedKeys);
        Assert.Contains(parent.Key, movement.AffectedKeys);
        Assert.Equal(new Rect(8, 8, 14, 12), movement.Bounds);
        doc.Commit([], parent);
        Assert.Equal(new Rect(13, 8, 9, 12), changes[^1].Bounds);
        doc.History(false);
        Assert.Equal(changes[^2].Bounds, changes[^1].Bounds);
    }

    [Fact]
    public void CyclicRelationsAreVisitedOnceEvenWhenARuleThrows()
    {
        var doc = new Document();
        var a = new Key(Kind.Relation, 1);
        var b = new Key(Kind.Relation, 2);
        var visits = new List<Key>();
        doc.SetFeatureRules(null, null, relation: f =>
        {
            visits.Add(f.Key);
            throw new InvalidOperationException("Failed rule");
        });
        doc.Merge([
            new(a, 1, default, [], members: [new(b, "")]),
            new(b, 1, default, [], members: [new(a, "")]),
        ]);
        Assert.Equal(2, visits.Count);
        visits.Clear();
        DocumentChange? change = null;
        doc.Changed += batch => change = batch;
        doc.Commit([doc.Find(a)! with { Tags = new Dictionary<string, string> { ["name"] = "A" } }]);
        Assert.Equal(2, visits.Count);
        Assert.Equal(2, change!.AffectedKeys.Length);
        Assert.Equal(2, doc.Revision);
    }

    [Fact]
    public void SnapshotAndHistoryDoNotShareWritableInputs()
    {
        long[] nodes = [1, 2];
        var tags = new Dictionary<string, string> { { "name", "Original" } };
        Member[] members = [new(Key.N(1), "stop")];
        var way = new Feature(new(Kind.Way, 3), 1, default, nodes, tags);
        var relation = new Feature(new(Kind.Relation, 4), 1, default, [], null, members);
        var doc = new Document();
        doc.Merge([new(Key.N(1), 1, default, []), new(Key.N(2), 1, default, []), way, relation]);
        var snapshot = doc.Snapshot(false);
        tags.Clear();
        nodes[0] = 42;
        members[0] = new(Key.N(42), "");
        Assert.Equal(1, way.Nodes[0]);
        Assert.Equal(Key.N(1), relation.Members[0].Ref);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<Key, Feature>)doc.Items).Clear());
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)way.Tags).Clear());
        doc.Commit([way with { Tags = tags }]);
        tags["name"] = "Changed later";
        Assert.Empty(doc.Find(way.Key)!.Tags);
        doc.History(false);
        Assert.Equal("Original", doc.Find(way.Key)!.Get("name"));
        Assert.Equal("Original", snapshot.Single(f => f.Key == way.Key).Get("name"));
    }

    [Fact]
    public void InvalidOrStaleTransactionsLeaveTheDocumentAlone()
    {
        var doc = new Document();
        var a = doc.Node(new(4, 5));
        var invalid = doc.BeginTransaction();
        invalid.Put(a);
        invalid.Put(doc.Way([a.Key.Id, 100], false));
        Assert.Throws<InvalidOperationException>(invalid.Commit);
        Assert.Empty(doc.Items);
        Assert.Empty(doc.Index.Shapes);
        Assert.Equal(0, doc.Revision);
        Assert.Equal(0, doc.UndoCount);
        var stale = doc.BeginTransaction();
        stale.Put(a);
        doc.Merge([new(Key.N(100), 1, default, [])]);
        Assert.Throws<InvalidOperationException>(stale.Commit);
        Assert.Single(doc.Items);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public void NodeMovementIncludesParentAndOldAndNewExtents()
    {
        var doc = new Document();
        var a = new Feature(Key.N(1), 1, new(10, 10), []);
        var b = new Feature(Key.N(2), 1, new(20, 10), []);
        var way = doc.Way([1, 2], false);
        doc.Merge([a, b, way]);
        DocumentChange? change = null;
        doc.Changed += batch => change = batch;
        doc.Commit([a with { Position = new(15, 18) }], origin: "move");
        Assert.NotNull(change);
        Assert.Single(change.Edits);
        Assert.Contains(way.Key, change.AffectedKeys);
        Assert.Equal(new Rect(10, 10, 10, 8), change.Bounds);
        Assert.Equal("move", change.Origin);
    }

    [Fact]
    public void ChangeBatchesFollowHistoryAndMergeDirection()
    {
        var doc = new Document();
        var changes = new List<DocumentChange>();
        doc.Changed += changes.Add;
        var a = new Feature(Key.N(1), 1, new(10, 20), []);
        doc.Merge([a]);
        doc.Merge([a]);
        var transaction = doc.BeginTransaction("test");
        var b = doc.Node(new(12, 14));
        transaction.Put(doc.Way([1, b.Key.Id], false));
        transaction.Put(b);
        transaction.Put(a with { Position = new(11, 20) });
        transaction.Commit();
        Assert.Throws<InvalidOperationException>(transaction.Commit);
        Assert.Equal(1, doc.UndoCount);
        Assert.Equal(3, changes[1].Edits.Length);
        Assert.Equal("test", changes[1].Origin);
        doc.History(false);
        Assert.Equal(a, changes[2].Edits.Last().After);
        Assert.Null(changes[2].Edits[0].After);
        doc.History(true);
        doc.Revert(doc.Items.Keys);
        Assert.Equal(
            new[]
            {
                ChangeKind.Merge,
                ChangeKind.Commit,
                ChangeKind.Undo,
                ChangeKind.Redo,
                ChangeKind.Revert,
            },
            changes.Select(change => change.Kind)
        );
        Assert.Equal(new long[] { 1, 2, 3, 4, 5 }, changes.Select(change => change.Revision));
        Assert.False(doc.Dirty);
    }
}

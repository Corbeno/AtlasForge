namespace AtlasForge.Tests;

public class TransactionTests
{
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

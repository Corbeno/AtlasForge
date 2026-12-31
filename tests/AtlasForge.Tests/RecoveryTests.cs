namespace AtlasForge.Tests;

public class RecoveryTests
{
    [Fact]
    public void CheckpointForkPreservesHistoryAndBothBaselines()
    {
        var doc = new Document();
        var node = new Feature(Key.N(7), 3, new(1.23, 4.56), [], new() { ["name"] = "First" })
        {
            Revision = new("Mapper", DateTimeOffset.UtcNow, 42) { Uid = 17 },
        };
        var deleted = new Feature(Key.N(8), 1, new(5, 6), []);
        doc.Merge([node, deleted]);
        var saved = node with { Position = new(10, 20) };
        doc.Commit([saved]);
        doc.MarkSaved([.. doc.UnsavedChanges]);
        doc.Commit([node], deleted);
        var local = doc.Node(new(12, 34));
        doc.Commit([local]);
        doc.History(false);
        var write = doc.CaptureCheckpoint();
        var revision = doc.Revision;
        doc.History(true);
        doc.MarkSaved([.. doc.UnsavedChanges]);

        using var stream = new MemoryStream();
        write(stream);
        stream.Position = 0;
        var fork = new Document();
        fork.LoadCheckpoint(stream);
        Assert.Equal(revision, fork.Revision);
        Assert.Equal(2, fork.UndoCount);
        Assert.Equal(1, fork.RedoCount);
        Assert.Equal(2, fork.UnsavedChanges.Count);
        Assert.Equal(node.Revision, fork.Items[node.Key].Revision);
        Assert.Equal("First", fork.Items[node.Key].Get("name"));
        Assert.Equal(node.Position, fork.Items[node.Key].Position);
        Assert.Equal("delete", Assert.Single(fork.Snapshot(true)).Action);
        Assert.True(fork.Allocate() < local.Key.Id);
        fork.History(true);
        Assert.Equal("create", fork.Items[local.Key].Action);
        fork.History(false);
        fork.History(false);
        Assert.False(fork.Dirty);
        Assert.Equal(saved.Position, fork.Items[node.Key].Position);
        Assert.Equal("modify", Assert.Single(fork.Snapshot(true)).Action);
        fork.History(true);
        fork.Revert([node.Key, deleted.Key]);
        Assert.False(fork.Dirty);
        fork.Commit([node]);
        Assert.Empty(fork.Snapshot(true));
    }

    [Fact]
    public void InterruptedWriteKeepsLastCompleteSessionAndExcludesLiveEditors()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var doc = new Document();
            var a = doc.Node(new(10, 20));
            var b = doc.Node(new(11, 21));
            var way = doc.Way([a.Key.Id, b.Key.Id], false);
            var relation = new Feature(
                new(Kind.Relation, doc.Allocate()),
                0,
                default,
                [],
                members: [new(way.Key, "outer")]
            );
            doc.Commit([a, b, way, relation]);
            var info = new SessionInfo("My map", false, 10, 20, 17, [way.Key]);
            using (var slot = RecoverySlot.Create(dir.FullName))
            {
                slot.Stage(info, doc.CaptureCheckpoint());
                slot.Publish();
                Assert.Empty(RecoverySlot.Available(dir.FullName));
                Assert.Throws<IOException>(() => slot.Stage(info, _ => throw new IOException()));
            }
            var path = Assert.Single(RecoverySlot.Available(dir.FullName));
            using var recovered = new RecoverySlot(path);
            var header = recovered.Describe();
            Assert.Equal(info, header with { Selection = info.Selection });
            Assert.Equal(info.Selection, header.Selection);
            var restored = new Document();
            recovered.Read(restored, header);
            Assert.True(restored.Dirty);
            Assert.Contains(way.Key, restored.Users(a.Key));
            Assert.Equal("outer", restored.Items[relation.Key].Members[0].Role);
            Assert.Contains(way.Key, restored.Index.Shapes.Keys);
            recovered.Discard();
            Assert.Empty(RecoverySlot.Available(dir.FullName));
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void ReplayIncludesDownloadsDeletesRevertsAndHistoryBranches()
    {
        var doc = new Document();
        var a = new Feature(Key.N(10), 1, new(1, 2), []);
        var b = new Feature(Key.N(11), 2, new(2, 3), []);
        doc.Merge([a, b]);
        doc.Commit([doc.Node(new(20, 30))]);
        using var snapshot = new MemoryStream();
        doc.CaptureCheckpoint()(snapshot);
        var changes = new List<DocumentChange>();
        doc.Changed += changes.Add;
        var way = new Feature(new(Kind.Way, 12), 3, default, [10, 11]);
        doc.Merge([way]);
        doc.Commit([a with { Position = new(3, 5) }], way, "remove");
        doc.Revert([way.Key]);
        doc.History(false);
        doc.History(true);
        doc.History(false);
        doc.Commit(
            [b with { Tags = new Dictionary<string, string> { ["name"] = "Updated" } }],
            origin: "branch"
        );
        using var log = new MemoryStream();
        Document.WriteChanges(log, changes);
        snapshot.Position = 0;
        log.Position = 0;
        var copy = new Document();
        copy.LoadCheckpoint(snapshot);
        copy.ReplayChanges(log);
        Assert.Equal(doc.State, copy.State);
        Assert.Equal(doc.Revision, copy.Revision);
        Assert.Equal(doc.Changes, copy.Changes);
        Assert.Equal(doc.UndoCount, copy.UndoCount);
        Assert.Equal(0, copy.RedoCount);
        Assert.Equal(doc.UnsavedChanges.Count, copy.UnsavedChanges.Count);
        Assert.Equal("Updated", copy.Items[b.Key].Get("name"));
        Assert.Contains(way.Key, copy.Removed.Keys);
        copy.History(false);
        Assert.Empty(copy.Items[b.Key].Tags);
        copy.Revert([a.Key, way.Key]);
        Assert.Equal(a.Position, copy.Items[a.Key].Position);
        Assert.Contains(way.Key, copy.Users(b.Key));
        Assert.Equal(doc.Allocate(), copy.Allocate());
        log.Position = 0;
        Assert.Throws<InvalidDataException>(() => copy.ReplayChanges(log));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InterruptedAppendRecoversCompleteBatchesAndCanResume(bool corruptPayload)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var doc = new Document();
            var first = doc.Node(new(5, 5));
            doc.Commit([first]);
            var info = new SessionInfo("Test", true, 5, 5, 17, [first.Key]);
            using (var slot = RecoverySlot.Create(dir.FullName))
            {
                slot.Stage(info, doc.CaptureCheckpoint());
                slot.Publish();
                var changes = new List<DocumentChange>();
                doc.Changed += changes.Add;
                doc.Commit([doc.Node(new(6, 6))]);
                slot.Append(info with { Zoom = 19 }, changes);
                changes.Clear();
                doc.Commit([doc.Node(new(7, 7))]);
                slot.Append(info, changes);
            }
            var path = Assert.Single(RecoverySlot.Available(dir.FullName));
            using (var log = File.OpenWrite(path + ".log"))
            {
                if (corruptPayload)
                {
                    log.Position = log.Length - 8;
                    log.Write(new byte[8]);
                }
                else
                    log.SetLength(log.Length - 4);
            }
            using (var slot = new RecoverySlot(path))
            {
                var restored = new Document();
                var view = slot.Read(restored, slot.Describe());
                Assert.True(slot.IncompleteTail);
                Assert.Equal(19, view.Zoom);
                Assert.Equal(2, restored.Items.Count);
                var changes = new List<DocumentChange>();
                restored.Changed += changes.Add;
                restored.Commit([restored.Node(new(9, 9))]);
                slot.Append(info, changes);
            }
            using (var slot = new RecoverySlot(path))
            {
                var resumed = new Document();
                slot.Read(resumed, slot.Describe());
                Assert.False(slot.IncompleteTail);
                Assert.Equal(3, resumed.Items.Count);
                Assert.Equal(9, resumed.Items[Key.N(-3)].Position.X);
                var oldLog = File.ReadAllBytes(path + ".log");
                slot.Stage(info, resumed.CaptureCheckpoint());
                slot.Publish();
                // Interruption after replacing the base but before deleting the old log.
                File.WriteAllBytes(path + ".log", oldLog);
                var compacted = new Document();
                slot.Read(compacted, slot.Describe());
                Assert.Equal(resumed.Revision, compacted.Revision);
                slot.Discard();
            }
            Assert.Empty(Directory.GetFiles(dir.FullName));
        }
        finally
        {
            dir.Delete(true);
        }
    }
}

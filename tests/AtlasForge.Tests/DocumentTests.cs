namespace AtlasForge.Tests;

public class DocumentTests
{
    readonly Document doc = new();
    readonly Feature a = new(Key.N(1), 1, new(120, 80), [], new());
    readonly Feature b = new(Key.N(2), 1, new(122, 81), [], new());
    readonly Feature way = new(new(Kind.Way, 3), 1, default, [1, 2], new() { ["highway"] = "path" });

    [Fact]
    public void ExportQueueMatchesFullSnapshotThroughDeleteSaveAndUndo()
    {
        doc.Merge([
            a with
            {
                Action = "modify",
            },
            b,
            new Feature(Key.N(42), 1, default, [], action: "delete"),
        ]);
        void Check()
        {
            var all = doc.Snapshot(false).Where(f => f.Action != null).OrderBy(f => f.Key.Id).ToArray();
            Assert.Equal(all.Length, doc.Changes);
            Assert.Equal(all, doc.Snapshot(true).OrderBy(f => f.Key.Id));
        }
        Check();
        doc.Commit([b with { Position = new(34, 12) }], doc.Items[a.Key]);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        Check();
        doc.History(false);
        Check();
        doc.History(true);
        Check();
    }

    [Fact]
    public void InvalidBatchIdentifiesTheFeatureAndLeavesEarlierUpdatesUnapplied()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            doc.CommitBatch([a, way with { Nodes = [1] }], [])
        );
        Assert.Contains(way.Key.ToString(), error.Message);
        Assert.Contains("at least two nodes", error.Message);
        Assert.Null(doc.Find(a.Key));
        Assert.Equal(0, doc.Changes);
    }

    [Fact]
    public void BatchPreservesExistingGapsButRejectsNewMissingNodes()
    {
        doc.Merge([a, way]);
        var changed = way with { Tags = new Dictionary<string, string> { ["highway"] = "track" } };
        doc.CommitBatch([changed], []);
        var error = Assert.Throws<InvalidOperationException>(() =>
            doc.CommitBatch([changed with { Nodes = [1, 2, 99] }], [])
        );
        Assert.Contains("99", error.Message);
        Assert.Equal(way.Nodes, doc.Find(way.Key)!.Nodes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoringPublishedContentClearsExportEvenAcrossWorkspaceSave(bool save)
    {
        doc.Merge([a, b, way]);
        doc.Commit([way with { Tags = new Dictionary<string, string> { ["highway"] = "track" } }]);
        if (save)
            doc.MarkSaved(doc.UnsavedChanges.ToArray());
        doc.Commit([way with { Tags = new Dictionary<string, string>(way.Tags) }]);
        Assert.Equal(save, doc.Dirty);
        Assert.Equal(0, doc.Changes);
        Assert.Null(doc.Find(way.Key)!.Action);
        Assert.Empty(doc.Snapshot(true));
        doc.History(false);
        Assert.Equal("modify", Assert.Single(doc.Snapshot(true)).Action);
        doc.History(true);
        Assert.Empty(doc.Snapshot(true));
        if (save)
        {
            doc.Revert([way.Key]);
            Assert.False(doc.Dirty);
            Assert.Equal("track", Assert.Single(doc.Snapshot(true)).Get("highway"));
        }
    }

    [Fact]
    public void RedoChecksDownloadedParentsBeforeApplyingAnyPartOfTheStep()
    {
        doc.Merge([a, b]);
        doc.Commit([b with { Position = new(230, 100) }], a);
        doc.History(false);
        doc.Merge([way]);
        var revision = doc.Revision;
        Assert.Throws<InvalidOperationException>(() => doc.History(true));
        Assert.Equal(revision, doc.Revision);
        Assert.Equal(1, doc.RedoCount);
        Assert.Equal(0, doc.UndoCount);
        Assert.Same(a, doc.Find(a.Key));
        Assert.Same(b, doc.Find(b.Key));
        Assert.Contains(way.Key, doc.Users(a.Key));
        Assert.False(doc.Dirty);
        Assert.Empty(doc.Snapshot(true));
    }

    [Fact]
    public void RedoCanRemoveAChildWithItsParentAfterAnUnrelatedDownload()
    {
        doc.Merge([a, b, way]);
        doc.CommitBatch([], [way, a]);
        doc.History(false);
        doc.Merge([b with { Key = Key.N(42) }]);
        doc.History(true);
        Assert.Equal(2, doc.Removed.Count);
        Assert.Empty(doc.Users(a.Key));
        Assert.NotNull(doc.Find(Key.N(42)));
    }

    [Fact]
    public void UndoCannotRemoveANewlyReferencedRelationMember()
    {
        var node = doc.Node(new(1, 2));
        doc.Commit([node]);
        doc.Merge([new(new(Kind.Relation, 1), 1, default, [], null, [new(node.Key, "stop")])]);
        Assert.Throws<InvalidOperationException>(() => doc.History(false));
        Assert.Equal(1, doc.UndoCount);
        Assert.Equal(0, doc.RedoCount);
        Assert.Equal("create", Assert.Single(doc.Snapshot(true)).Action);
    }

    [Fact]
    public void ReviewCombinesEditsAndIgnoresDownloadsAndRevertedContent()
    {
        doc.Merge([a, b, way with { Action = "modify" }]);
        Assert.Empty(doc.UnsavedChanges);
        doc.Commit([way with { Tags = new Dictionary<string, string>() { ["name"] = "First" } }]);
        doc.Commit([
            way with
            {
                Nodes = [2, 1],
                Tags = new Dictionary<string, string>() { ["name"] = "Last", ["highway"] = "track" },
            },
        ]);
        var change = new Change(Assert.Single(doc.UnsavedChanges));
        Assert.Contains("highway=path → track", change.Preview());
        Assert.Equal(
            new[]
            {
                "- Nodes   1 → 2",
                "+ Nodes   2 → 1",
                "- highway=path",
                "+ highway=track",
                "+ name=Last",
            },
            change.Lines()
        );
        doc.Commit([way with { Nodes = [1, 2], Tags = new Dictionary<string, string>(way.Tags) }]);
        Assert.False(doc.Dirty);
        Assert.Single(doc.Snapshot(true));
    }

    [Fact]
    public void ReviewUsesTheWrittenSnapshotEvenAfterUndoAndBranching()
    {
        doc.Merge([a, b]);
        var moved = a with { Position = new(500, 200) };
        doc.Commit([moved]);
        var saved = doc.UnsavedChanges.ToArray();
        doc.History(false);
        doc.Commit([], b);
        doc.MarkSaved(saved);
        Assert.Equal(2, doc.UnsavedChanges.Count);
        doc.History(false);
        var edit = Assert.Single(doc.UnsavedChanges);
        Assert.Equal(moved.Position, edit.Before!.Position);
        Assert.Equal(a, edit.After);
        Assert.Equal("Moved", Assert.Single(new Change(edit).Lines()));
        doc.Commit([moved]);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public void ReviewTracksCreationsAndDeletionsAcrossSaveAndHistory()
    {
        doc.Merge([a]);
        var node = doc.Node(new(200, 200)) with
        {
            Tags = new Dictionary<string, string>() { ["name"] = "Cafe" },
        };
        doc.Commit([node]);
        doc.Commit([], doc.Find(node.Key));
        Assert.Empty(doc.UnsavedChanges);
        doc.History(false);
        doc.Commit([], a);
        Assert.Equal(2, doc.UnsavedChanges.Count);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        Assert.Empty(doc.UnsavedChanges);
        Assert.Equal(2, doc.Snapshot(true).Length);
        doc.History(false);
        Assert.Null(Assert.Single(doc.UnsavedChanges).Before);
        doc.History(true);
        Assert.False(doc.Dirty);
        doc.Commit([], doc.Find(node.Key));
        var deletion = new Change(Assert.Single(doc.UnsavedChanges));
        Assert.Equal("Deleted", deletion.Action);
        Assert.Contains("- name=Cafe", deletion.Lines());
    }

    [Fact]
    public void ReviewResolvesOriginalVerticesAfterMovingAndDeletingAWay()
    {
        doc.Merge([a, b, way]);
        var moved = a with
        {
            Position = new(500, 200),
            Tags = new Dictionary<string, string>() { ["name"] = "Cafe" },
        };
        doc.Commit([moved]);
        var change = new Change(Assert.Single(doc.UnsavedChanges));
        Assert.Equal("Moved", change.Action);
        Assert.Equal("+ name=Cafe", change.Preview());
        var geometry = new ChangeGeometry(doc);
        Assert.Equal(new[] { moved.Position, b.Position }, Assert.Single(geometry.Paths(way, false)));
        Assert.Equal(new[] { a.Position, b.Position }, Assert.Single(geometry.Paths(way, true)));
        doc.CommitBatch([], [way, doc.Find(a.Key)!, b]);
        geometry = new ChangeGeometry(doc);
        Assert.Equal(new[] { a.Position, b.Position }, Assert.Single(geometry.Paths(way, true)));
        Assert.Empty(geometry.Paths(way, false));
    }

    [Fact]
    public void MovingSeveralVerticesDrawsOneWayAndOneCenterConnector()
    {
        doc.Merge([a, b, way]);
        var delta = new Point(10, 20);
        doc.Commit([a with { Position = a.Position + delta }, b with { Position = b.Position + delta }]);
        var preview = Assert.Single(new ChangeGeometry(doc).Previews());
        Assert.Equal(way.Key, preview.Key);
        Assert.Equal(new[] { a.Position, b.Position }, Assert.Single(preview.Previous));
        Assert.Equal(new[] { a.Position + delta, b.Position + delta }, Assert.Single(preview.Current));
        var center = new Point(121, 80.5);
        Assert.Equal(new Movement(way.Key, center, center + delta), Assert.Single(preview.Movements));
    }

    [Fact]
    public void ReshapingABuildingConnectsOnlyMovedCornersEvenWhenTheyShiftTogether()
    {
        var c = a with { Key = Key.N(4), Position = new(125, 90) };
        var building = way with { Nodes = [1, 2, 4, 1] };
        doc.Merge([a, b, c, building]);
        var delta = new Point(-5, 0);
        doc.Commit([a with { Position = a.Position + delta }, b with { Position = b.Position + delta }]);
        var partial = Assert.Single(new ChangeGeometry(doc).Previews());
        Assert.Equal(
            new[]
            {
                new Movement(a.Key, a.Position, a.Position + delta),
                new Movement(b.Key, b.Position, b.Position + delta),
            },
            partial.Movements
        );

        doc.Commit([c with { Position = c.Position + delta }]);
        var translated = Assert.Single(new ChangeGeometry(doc).Previews());
        var center = new Point(122.5, 85);
        Assert.Equal(new Movement(building.Key, center, center + delta), Assert.Single(translated.Movements));

        doc.History(false);
        Assert.Equal(partial.Movements, Assert.Single(new ChangeGeometry(doc).Previews()).Movements);
    }

    [Fact]
    public void MovingEveryVertexDifferentlyKeepsIndividualLinesEvenWithAnUnchangedCenter()
    {
        doc.Merge([a, b, way]);
        var delta = new Point(1, 0);
        doc.Commit([a with { Position = a.Position - delta }, b with { Position = b.Position + delta }]);
        var preview = Assert.Single(new ChangeGeometry(doc).Previews());
        Assert.Equal(
            new[]
            {
                new Movement(a.Key, a.Position, a.Position - delta),
                new Movement(b.Key, b.Position, b.Position + delta),
            },
            preview.Movements
        );
    }

    [Fact]
    public void SingleTagSnapshotsAreImmutableAndCaseSensitive()
    {
        var tags = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["building"] = "yes" };
        var first = a with { Tags = tags };
        var second = b with { Tags = new Dictionary<string, string> { ["building"] = "yes" } };
        Assert.Same(first.Tags, second.Tags);
        tags["building"] = "Yes";
        var edited = first with { Tags = tags };
        Assert.Equal("yes", first.Get("building"));
        Assert.Equal("Yes", edited.Get("building"));
        tags.Clear();
        tags.Add("Building", "Yes");
        var renamed = edited with { Tags = tags };
        Assert.Equal("", renamed.Get("building"));
        Assert.Equal("Yes", renamed.Get("Building"));
    }

    [Fact]
    public void RelationMembershipSurvivesDetachingARepeatedWay()
    {
        var loop = way with { Nodes = [1, 2, 1, 2] };
        var group = new Feature(
            new(Kind.Relation, 7),
            1,
            default,
            [],
            new() { ["type"] = "site" },
            [new(a.Key, "entrance"), new(a.Key, "label")]
        );
        doc.Merge([group, loop, a, b]);
        Assert.Equal(2, doc.Index.Shapes[a.Key].WayUses);
        doc.Commit([], loop);
        Assert.Equal(group.Key, Assert.Single(doc.Users(a.Key)));
        Assert.Equal(0, doc.Index.Shapes[a.Key].WayUses);
        doc.History(false);
        Assert.Equal(2, doc.Index.Shapes[a.Key].WayUses);
        doc.Commit([], group);
        Assert.Equal(loop.Key, Assert.Single(doc.Users(a.Key)));
        Assert.Equal(2, doc.Index.Shapes[a.Key].WayUses);
    }

    [Fact]
    public void RepeatedReferencesStayDistinctFromSharedParentsAcrossUndo()
    {
        var loop = way with { Nodes = [1, 2, 1, 2] };
        var other = way with { Key = new(Kind.Way, 4) };
        doc.Merge([a, b, loop]);
        Assert.Equal(loop.Key, Assert.Single(doc.Users(a.Key)));
        Assert.False(doc.Index.Shapes[a.Key].HoverOnly);
        doc.Merge([other]);
        Assert.Equal([loop.Key, other.Key], doc.Users(a.Key).OrderBy(k => k.Id));
        doc.Commit([], loop);
        Assert.Equal(other.Key, Assert.Single(doc.Users(a.Key)));
        Assert.True(doc.Index.Shapes[a.Key].HoverOnly);
        doc.History(false);
        Assert.Equal([loop.Key, other.Key], doc.Users(a.Key).OrderBy(k => k.Id));
        Assert.False(doc.Index.Shapes[a.Key].HoverOnly);
    }

    [Fact]
    public void SharedVertexTagsHighlightEachParentOnceWithoutMovement()
    {
        var other = way with { Key = new(Kind.Way, 4), Nodes = [2, 1, 2] };
        doc.Merge([a, b, way, other]);
        doc.Commit([
            b with
            {
                Tags = new Dictionary<string, string>() { ["name"] = "Crossing" },
            },
            way with
            {
                Tags = new Dictionary<string, string>(),
            },
        ]);
        var previews = new ChangeGeometry(doc).Previews().ToArray();
        Assert.Equal(2, previews.Length);
        Assert.All(previews, preview =>
        {
            Assert.Equal(Kind.Way, preview.Key.Type);
            Assert.Empty(preview.Previous);
            Assert.Empty(preview.Movements);
            Assert.True(Assert.Single(preview.Current).Length >= 2);
        });
    }

    [Fact]
    public void AddedAndDeletedWaysSuppressVertexCirclesButStandaloneNodesKeepThem()
    {
        doc.Merge([a, b, way]);
        doc.CommitBatch([], [a, b, way]);
        var deleted = Assert.Single(new ChangeGeometry(doc).Previews());
        Assert.Equal(way.Key, deleted.Key);
        Assert.Equal(new[] { a.Position, b.Position }, Assert.Single(deleted.Previous));
        Assert.Empty(deleted.Current);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        doc.History(false);
        var added = Assert.Single(new ChangeGeometry(doc).Previews());
        Assert.True(added.Added);
        Assert.Equal(way.Key, added.Key);
        Assert.Empty(added.Movements);
        var point = doc.Node(new(300, 400));
        doc.Commit([point]);
        var standalone = new ChangeGeometry(doc).Previews().Single(p => p.Key == point.Key);
        Assert.Equal(point.Position, Assert.Single(Assert.Single(standalone.Current)));
    }

    [Fact]
    public void ReviewGroupsVertexEditsInWayOrderWithoutDuplicatingTheClosingNode()
    {
        var c = a with { Key = Key.N(4), Position = new(126, 90) };
        var ring = way with { Nodes = [2, 1, 4, 2] };
        doc.Merge([a, b, c, ring]);
        doc.Commit([
            a with
            {
                Position = new(130, 80),
            },
            b with
            {
                Tags = new Dictionary<string, string>() { ["name"] = "Gate" },
            },
        ]);
        var group = Assert.Single(new ChangeGeometry(doc).Groups());
        Assert.Equal(ring.Key, group.Feature.Key);
        Assert.Equal("Nodes edited", group.Action);
        Assert.Equal(new[] { b.Key, a.Key }, group.NodeEdits.Select(n => n.Feature.Key));
        Assert.Equal("+ name=Gate", group.NodeEdits[0].Preview());
        Assert.Equal("Moved", group.NodeEdits[1].Action);
        Assert.Equal(2, doc.UnsavedChanges.Count);
        doc.Commit([ring with { Tags = new Dictionary<string, string>() { ["name"] = "Court" } }]);
        var updated = Assert.Single(new ChangeGeometry(doc).Groups());
        Assert.Contains("+ name=Court", updated.Preview());
        Assert.Equal(2, updated.NodeEdits.Length);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        Assert.Empty(new ChangeGeometry(doc).Groups());
    }

    [Fact]
    public void SharedAndDeletedVerticesStayUnderTheirWaysWhileStandalonePointsStayVisible()
    {
        var other = way with { Key = new(Kind.Way, 4), Nodes = [2, 1] };
        doc.Merge([a, b, way, other]);
        var point = doc.Node(new(200, 300));
        doc.Commit([point, b with { Position = new(124, 83) }]);
        var groups = new ChangeGeometry(doc).Groups().ToArray();
        Assert.Equal(new[] { point.Key, way.Key, other.Key }, groups.Select(g => g.Feature.Key));
        Assert.All(groups.Skip(1), g => Assert.Equal(b.Key, Assert.Single(g.NodeEdits).Feature.Key));
        doc.CommitBatch([], [way, other, a, doc.Find(b.Key)!]);
        var deleted = new ChangeGeometry(doc).Groups().Where(g => g.Action == "Deleted").ToArray();
        Assert.Equal(2, deleted.Length);
        Assert.All(deleted, g =>
        {
            Assert.Equal(2, g.NodeEdits.Length);
            Assert.All(g.NodeEdits, child => Assert.Equal("Deleted", child.Action));
        });
    }

    [Fact]
    public void RevertRestoresOnlyTheChosenRowWithItsSavedExportState()
    {
        doc.Merge([a, b]);
        doc.Commit([a with { Tags = new Dictionary<string, string>() { ["name"] = "Saved" } }]);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        doc.Commit([a with { Position = new(234, 345) }]);
        doc.Commit([a with { Tags = new Dictionary<string, string>() { ["name"] = "Latest" } }]);
        doc.Commit([b with { Position = new(220, 330) }]);
        var other = doc.Find(b.Key);
        new ChangeGeometry(doc).Groups().Single(c => c.Feature.Key == a.Key).Revert(doc);
        Assert.Same(other, doc.Find(b.Key));
        Assert.Equal("Saved", doc.Find(a.Key)!.Get("name"));
        Assert.Equal("modify", doc.Find(a.Key)!.Action);
        Assert.Equal(b.Key, Assert.Single(doc.UnsavedChanges).After!.Key);
        doc.History(false);
        Assert.Equal("Latest", doc.Find(a.Key)!.Get("name"));
        doc.History(true);
        Assert.Equal("Saved", doc.Find(a.Key)!.Get("name"));
    }

    [Fact]
    public void RevertChildThenGroupRestoresTheWayInOneHistoryStep()
    {
        doc.Merge([a, b, way]);
        doc.Commit([
            a with
            {
                Position = new(140, 150),
            },
            b with
            {
                Position = new(130, 140),
            },
            way with
            {
                Tags = new Dictionary<string, string>(),
            },
        ]);
        var group = Assert.Single(new ChangeGeometry(doc).Groups());
        group.NodeEdits[0].Revert(doc);
        Assert.Equal(a, doc.Find(a.Key));
        Assert.Equal(2, doc.Changes);
        Assert.Equal(2, doc.UnsavedChanges.Count);
        Assert.Single(new ChangeGeometry(doc).Groups()).Revert(doc);
        Assert.False(doc.Dirty);
        Assert.Empty(doc.Snapshot(true));
        Assert.Equal(way, doc.Find(way.Key));
        Assert.Equal(b.Position, doc.Index.Shapes[way.Key].Points[1]);
        doc.History(false);
        Assert.Equal(2, doc.UnsavedChanges.Count);
    }

    [Fact]
    public void RevertingInsertedOrDeletedVertexRepairsParentAndPreservesTags()
    {
        doc.Merge([a, b, way]);
        var node = doc.Node(new(121, 80));
        doc.Commit([
            node,
            way with
            {
                Nodes = [1, node.Key.Id, 2],
                Tags = new Dictionary<string, string>() { ["name"] = "Lane" },
            },
        ]);
        Assert.Single(Assert.Single(new ChangeGeometry(doc).Groups()).NodeEdits).Revert(doc);
        Assert.Null(doc.Find(node.Key));
        Assert.Equal<long>(way.Nodes, doc.Find(way.Key)!.Nodes);
        Assert.Equal("Lane", doc.Find(way.Key)!.Get("name"));
        Assert.Single(doc.Snapshot(true));
        doc.History(false);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        doc.Commit(
            [way with { Tags = new Dictionary<string, string>() { ["name"] = "Lane" } }],
            doc.Find(node.Key)
        );
        doc.Revert([node.Key]);
        Assert.False(doc.Dirty);
        Assert.Equal(new long[] { 1, node.Key.Id, 2 }, doc.Find(way.Key)!.Nodes);
        Assert.Contains(way.Key, doc.Users(node.Key));
    }

    [Fact]
    public void RevertDeletedWayAndUndoPreserveDeletionRecords()
    {
        doc.Merge([a, b, way]);
        doc.CommitBatch([], [a, b, way]);
        Assert.Single(new ChangeGeometry(doc).Groups()).Revert(doc);
        Assert.False(doc.Dirty);
        Assert.Empty(doc.Snapshot(true));
        Assert.Contains(way.Key, doc.Users(a.Key));
        doc.History(false);
        Assert.Equal(3, doc.Removed.Count);
        doc.MarkSaved(doc.UnsavedChanges.ToArray());
        doc.History(false);
        Assert.Single(new ChangeGeometry(doc).Groups()).Revert(doc);
        Assert.False(doc.Dirty);
        Assert.Equal(3, doc.Removed.Count);
        var exported = doc.Snapshot(true);
        Assert.Equal(
            [a.Key, b.Key, way.Key],
            exported.Select(f => f.Key).OrderBy(k => k.Type).ThenBy(k => k.Id)
        );
        Assert.All(exported, f => Assert.Equal("delete", f.Action));
    }

    [Fact]
    public void RevertNewWayKeepsSharedVertexAndInvalidChildRemovalIsAtomic()
    {
        doc.Merge([a, b]);
        var vertex = doc.Node(new(300, 400));
        var first = doc.Way([1, vertex.Key.Id], false);
        var second = doc.Way([vertex.Key.Id, 2], false);
        doc.Commit([first, second, vertex]);
        var group = new ChangeGeometry(doc).Groups().Single(g => g.Feature.Key == first.Key);
        var state = doc.State;
        Assert.Throws<InvalidOperationException>(() => group.NodeEdits.Single().Revert(doc));
        Assert.Equal(state, doc.State);
        group.Revert(doc);
        Assert.Null(doc.Find(first.Key));
        Assert.NotNull(doc.Find(vertex.Key));
        Assert.Equal(second.Key, Assert.Single(doc.Users(vertex.Key)));
        Assert.Single(new ChangeGeometry(doc).Groups()).Revert(doc);
        Assert.False(doc.Dirty);
        Assert.Empty(doc.Snapshot(true));
    }

    [Fact]
    public void BoxSelectionRequiresTheEntireWayAndTracksMovedVertices()
    {
        doc.Merge([a, b, way, doc.Node(new(1000, 1000))]);
        var box = new Avalonia.Rect(119, 79, 5, 5);
        Assert.Equal(3, doc.Index.Enclosed(box).Count());
        doc.Commit([b with { Position = new(126, 80) }]);
        Assert.Equal(a, Assert.Single(doc.Index.Enclosed(box)));
        doc.History(false);
        Assert.Contains(way, doc.Index.Enclosed(box));
        Assert.Equal(4, doc.Index.Enclosed(new(0, 0, 2000, 2000)).Count());
    }

    [Fact]
    public void WayArrivingBeforeItsLastNodeIsIndexedWhenComplete()
    {
        doc.Merge([a, way]);
        Assert.False(doc.Index.Shapes.ContainsKey(way.Key));
        doc.Merge([b]);
        Assert.Equal(b.Position, doc.Index.Shapes[way.Key].Points[1]);
    }

    [Fact]
    public void DragInvalidatesBothCellsAndSurvivesOverlappingDownloads()
    {
        doc.Merge([a, b, way]);
        doc.Index.TakeDirty();
        var moved = a with { Position = new(400, 200) };
        doc.Commit([moved]);
        doc.Merge([a, way]);
        Assert.Equal(moved.Position, doc.Index.Shapes[way.Key].Points[0]);
        Assert.Contains(Cell.At(a.Position), doc.Index.Dirty);
        Assert.Contains(Cell.At(moved.Position), doc.Index.Dirty);
        doc.History(false);
        Assert.Equal(a.Position, doc.Index.Shapes[way.Key].Points[0]);
        Assert.False(doc.Dirty);
        doc.History(true);
        Assert.Equal(moved.Position, doc.Index.Shapes[way.Key].Points[0]);
    }

    [Fact]
    public void ReferencedNodeCannotBeDeleted()
    {
        doc.Merge([a, b, way]);
        Assert.Throws<InvalidOperationException>(() => doc.Commit([], a));
        Assert.Equal(0, doc.UndoCount);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public void DeletedObjectStaysDeletedUntilUndo()
    {
        doc.Merge([a]);
        doc.Commit([], a);
        doc.Merge([a]);
        Assert.Null(doc.Find(a.Key));
        Assert.Equal("delete", Assert.Single(doc.Snapshot(true)).Action);
        doc.History(false);
        Assert.Equal(a, doc.Find(a.Key));
        Assert.Empty(doc.Snapshot(true));
    }

    [Fact]
    public void AreaAndNewVerticesFormOneUndoableEdit()
    {
        var nodes = new[] { doc.Node(new(10, 10)), doc.Node(new(60, 10)), doc.Node(new(10, 60)) };
        var area = doc.Way([.. nodes.Select(n => n.Key.Id), nodes[0].Key.Id], true);
        doc.Commit([.. nodes, area]);
        Assert.Null(doc.Index.Pick(new(20, 20), 0.5));
        Assert.Null(doc.Index.Pick(new(20, 20), 0.5, waysOnly: true));
        Assert.Equal(area.Key, doc.Index.Pick(new(35, 35), 0.5)?.Data.Key);
        Assert.Equal(nodes[0].Key, doc.Index.Pick(new(10, 10), 0.5)?.Data.Key);
        Assert.Equal(area.Key, doc.Index.Pick(new(10, 10), 0.5, waysOnly: true)?.Data.Key);
        doc.History(false);
        Assert.Empty(doc.Items);
        Assert.Empty(doc.Index.Shapes);
        doc.Commit([doc.Node(new(20, 20))]);
        Assert.Equal(0, doc.RedoCount);
    }

    [Fact]
    public void OsmXmlPreservesEscapedTagsAndNodeReferences()
    {
        doc.Merge([a, b, way with { Tags = new Dictionary<string, string>() { ["name"] = "A & B <Park>" } }]);
        using var xml = new MemoryStream();
        Osm.Write(xml, doc.Snapshot(false), false);
        xml.Position = 0;
        var loaded = Osm.Read(xml).Single(f => f.Key == way.Key);
        Assert.Equal("A & B <Park>", loaded.Get("name"));
        Assert.Equal<long>(way.Nodes, loaded.Nodes);
    }
}

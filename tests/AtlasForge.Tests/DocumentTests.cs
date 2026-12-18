namespace AtlasForge.Tests;

public class DocumentTests
{
    readonly Document doc = new();
    readonly Feature a = new(Key.N(1), 1, new(120, 80), [], new());
    readonly Feature b = new(Key.N(2), 1, new(122, 81), [], new());
    readonly Feature way = new(new(Kind.Way, 3), 1, default, [1, 2], new() { ["highway"] = "path" });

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
        doc.Index.Dirty.Clear();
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
        Assert.Empty(doc.Undo);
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
        Assert.Empty(doc.Redo);
    }

    [Fact]
    public void OsmXmlPreservesEscapedTagsAndNodeReferences()
    {
        doc.Merge([a, b, way with { Tags = new() { ["name"] = "A & B <Park>" } }]);
        using var xml = new MemoryStream();
        Osm.Write(xml, doc.Snapshot(false), false);
        xml.Position = 0;
        var loaded = Osm.Read(xml).Single(f => f.Key == way.Key);
        Assert.Equal("A & B <Park>", loaded.Get("name"));
        Assert.Equal(way.Nodes, loaded.Nodes);
    }
}

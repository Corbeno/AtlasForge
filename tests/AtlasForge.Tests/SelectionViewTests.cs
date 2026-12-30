namespace AtlasForge.Tests;

public class SelectionViewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BulkOutlineExpandsBothWindings(bool reverse)
    {
        Point[] corners = [new(0, 0), new(20, 0), new(20, 10), new(0, 10)];
        if (reverse)
            Array.Reverse(corners);
        Assert.True(EditingPlugin.OffsetFootprint(corners, 6));
        if (reverse)
            Array.Reverse(corners);
        Assert.Equal(new Point[] { new(-6, -6), new(26, -6), new(26, 16), new(-6, 16) }, corners);
    }

    [Fact]
    public void IrregularFootprintsUseGeneralOutline()
    {
        Assert.False(EditingPlugin.OffsetFootprint([new(0, 0), new(20, 0), new(5, 5), new(0, 20)], 6));
        Assert.False(EditingPlugin.OffsetFootprint([new(0, 0), new(20, 0), new(20, 0), new(0, 20)], 6));
    }

    readonly Document doc = new();
    readonly SelectionView view = new();
    readonly Feature a = new(Key.N(1), 1, new(10, 10), []);
    readonly Feature b = new(Key.N(2), 1, new(900, 10), []);

    [Fact]
    public void ZoomPanAndEditsRefreshVisibleShapes()
    {
        doc.Merge([a, b]);
        Key[] keys = [a.Key, b.Key];
        var left = new Rect(0, 0, 50, 50);
        var right = new Rect(880, 0, 50, 50);
        Assert.Equal(2, view.Update(doc, keys, new(0, 0, 1000, 100)).Count);
        Assert.Equal(a.Key, Assert.Single(view.Update(doc, keys, left)).Data.Key);
        Assert.Equal(b.Key, Assert.Single(view.Update(doc, keys, right)).Data.Key);
        doc.Commit([b with { Position = new(20, 10) }]);
        Assert.Empty(view.Update(doc, keys, right));
        Assert.Equal(2, view.Update(doc, keys, left).Count);
        Assert.Single(view.Update(doc, [b.Key], left));
        Assert.Empty(view.Update(doc, [], left));
    }

    [Fact]
    public void CrossingWaysAndNestedRelationMembersDrawOnce()
    {
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2]);
        var inner = new Feature(new(Kind.Relation, 1), 1, default, [], members: [new(way.Key, "")]);
        var outer = new Feature(new(Kind.Relation, 2), 1, default, [], members: [new(inner.Key, "")]);
        doc.Merge([a, b, way, inner, outer]);
        var region = new Rect(400, 0, 50, 50);
        Assert.Equal(way.Key, Assert.Single(view.Update(doc, [outer.Key, way.Key], region)).Data.Key);
        Key[] keys = [outer.Key];
        Assert.Single(view.Update(doc, keys, region));
        doc.Commit([inner with { Members = [new(a.Key, "")] }]);
        Assert.Empty(view.Update(doc, keys, region));
    }

    [Fact]
    public void LargeSelectionRetainsNodesAtViewEdges()
    {
        var nodes = Enumerable
            .Range(1, 5000)
            .Select(i => new Feature(Key.N(i), 1, new(i * 10, 10), []))
            .ToArray();
        doc.Merge(nodes);
        var keys = nodes.Select(n => n.Key).ToArray();
        Assert.Equal(Key.N(20), Assert.Single(view.Update(doc, keys, new(200, 10, 5, 5))).Data.Key);
        Assert.Equal(Key.N(4000), Assert.Single(view.Update(doc, keys, new(40000, 10, 5, 5))).Data.Key);
    }
}

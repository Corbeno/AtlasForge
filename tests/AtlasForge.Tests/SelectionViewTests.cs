namespace AtlasForge.Tests;

public class SelectionViewTests
{
    [Theory]
    [InlineData(-100, 5, 100, 5, 0, 5, 10, 5)]
    [InlineData(5, 100, 5, -100, 5, 10, 5, 0)]
    [InlineData(5, 5, 15, 15, 5, 5, 10, 10)]
    [InlineData(0, 0, 0, 0, 0, 0, 0, 0)]
    public void HighlightKeepsVisiblePartOfSegment(
        int x1,
        int y1,
        int x2,
        int y2,
        int left,
        int top,
        int right,
        int bottom
    )
    {
        var a = new Point(x1, y1);
        var b = new Point(x2, y2);
        Assert.True(HighlightClip.ClipSegment(ref a, ref b, new Rect(0, 0, 10, 10)));
        Assert.Equal(left, a.X, 9);
        Assert.Equal(top, a.Y, 9);
        Assert.Equal(right, b.X, 9);
        Assert.Equal(bottom, b.Y, 9);
    }

    [Fact]
    public void HighlightRejectsSegmentsAndRingsOutsideTheView()
    {
        var bounds = new Rect(0, 0, 10, 10);
        var a = new Point(-10, 2);
        var b = new Point(2, -10);
        Assert.False(HighlightClip.ClipSegment(ref a, ref b, bounds));
        Assert.Empty(HighlightClip.ClipRing([a, b, new(-10, -10), a], bounds));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ClippedAreaKeepsBothVisibleArmsAndInteriorParity(bool reverse)
    {
        Point[] ring =
        [
            new(-10, -10),
            new(20, -10),
            new(20, 20),
            new(7, 20),
            new(7, -5),
            new(3, -5),
            new(3, 20),
            new(-10, 20),
            new(-10, -10),
        ];
        if (reverse)
            Array.Reverse(ring);
        foreach (var view in new Rect[] { new(0, 0, 10, 10), new(0, 0, 2, 2) })
        {
            var clipped = HighlightClip.ClipRing(ring, view);
            Assert.NotEmpty(clipped);
            clipped.Add(clipped[0]);
            var result = clipped.ToArray();
            for (double x = 0.5; x < view.Width; x++)
            {
                var point = new Point(x, 1);
                Assert.Equal(Shape.Inside(point, ring), Shape.Inside(point, result));
            }
        }
    }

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
    public void MultipolygonUsesOneOutlineAndKeepsMemberHandles()
    {
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3]);
        var closing = new Feature(new(Kind.Way, 2), 1, default, [3, 1]);
        var area = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(way.Key, "outer"), new(closing.Key, "outer")]
        );
        var region = new Rect(0, 0, 1000, 100);
        doc.Merge([a, b, new(Key.N(3), 1, new(400, 80), []), way, area]);
        Key[] keys = [area.Key];
        MultipartShape Outline()
        {
            var parts = view.Update(doc, keys, region);
            Assert.True(view.IsAreaMember(doc.Index.Shapes[way.Key]));
            return Assert.IsType<MultipartShape>(Assert.Single(parts, p => !view.IsAreaMember(p)));
        }
        Assert.Single(Outline().Paths);
        doc.Merge([closing]);
        Assert.Single(Outline().Rings);
        Assert.True(view.IsAreaMember(doc.Index.Shapes[closing.Key]));
        view.Update(doc, [area.Key, way.Key], region);
        Assert.False(view.IsAreaMember(doc.Index.Shapes[way.Key]));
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

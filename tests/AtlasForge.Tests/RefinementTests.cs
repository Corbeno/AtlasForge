namespace AtlasForge.Tests;

public class RefinementTests
{
    static readonly Key Way = new(Kind.Way, 10);
    static readonly Key Other = new(Kind.Way, 11);

    static Document Map(params Point[] points)
    {
        var doc = new Document();
        doc.Merge([
            .. points.Select((p, i) => new Feature(Key.N(i + 1), 1, p, [])),
            new Feature(
                Way,
                2,
                default,
                points.Select((_, i) => (long)i + 1).ToArray(),
                new() { ["highway"] = "path" }
            ),
        ]);
        return doc;
    }

    static void RoundTrip(Document doc, Action edit)
    {
        var before = doc.Items.ToDictionary();
        edit();
        Assert.Equal(1, doc.UndoCount);
        var after = doc.Items.ToDictionary();
        doc.History(false);
        Assert.Equal(before, doc.Items);
        doc.History(true);
        Assert.Equal(after, doc.Items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConnectAndDetachKeepTheSameNode(bool move)
    {
        var doc = Map(new(10, 10), new(30, 10));
        doc.Merge([new(Key.N(3), 1, new(20, 11), [], new() { ["entrance"] = "yes" })]);
        var edit = new TopologyEdit(doc, [Key.N(3), Way]);
        edit.Connect(move, 3);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(new long[] { 1, 3, 2 }, doc.Items[Way].Nodes);
        Assert.Equal(move ? 10 : 11, doc.Items[Key.N(3)].Position.Y);
        doc.History(false);
        doc.History(true);
        var detach = new TopologyEdit(doc, [Key.N(3)]);
        detach.Detach();
        detach.Apply();
        Assert.Equal(new long[] { 1, 2 }, doc.Items[Way].Nodes);
        Assert.Equal("yes", doc.Items[Key.N(3)].Get("entrance"));
        doc.History(false);
        Assert.Equal(3, doc.Items[Way].Nodes.Length);
        doc.History(true);
        Assert.Empty(doc.Users(Key.N(3)));
    }

    [Fact]
    public async Task CancelledIntersectionScanLeavesGeometryAlone()
    {
        var doc = Map(new(10, 20), new(40, 20));
        doc.Merge([
            new(Key.N(3), 1, new(20, 10), []),
            new(Key.N(4), 1, new(20, 30), []),
            new(Other, 1, default, [3, 4]),
        ]);
        var edit = new TopologyEdit(doc, [Way, Other]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            edit.IntersectionsAsync(new CancellationToken(true))
        );
        Assert.False(edit.HasChanges);
        Assert.Equal(0, doc.UndoCount);
    }

    [Fact]
    public async Task IntersectionsReuseTJunctionAndOrderCutsAcrossMultipleWays()
    {
        var doc = Map(new(10, 20), new(40, 20));
        var third = new Key(Kind.Way, 12);
        doc.Merge([
            new(Key.N(3), 1, new(30, 10), []),
            new(Key.N(4), 1, new(30, 30), []),
            new(Key.N(5), 1, new(20, 20), []),
            new(Key.N(6), 1, new(20, 30), []),
            new(Other, 1, default, [3, 4]),
            new(third, 1, default, [5, 6]),
        ]);
        var edit = new TopologyEdit(doc, [Way, Other, third]);
        await edit.IntersectionsAsync(default);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(2, edit.IntersectionCount);
        var id = doc.Items[Other].Nodes[1];
        Assert.Equal(new long[] { 1, 5, id, 2 }, doc.Items[Way].Nodes);
        Assert.Equal(new Point(30, 20), doc.Items[Key.N(id)].Position);
        var repeat = new TopologyEdit(doc, [Way, Other, third]);
        await repeat.IntersectionsAsync(default);
        Assert.False(repeat.HasChanges);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CutPreservesTagsAndOnlySharesSplitVertex(bool split)
    {
        var doc = Map(new(10, 10), new(20, 10), new(30, 10), new(40, 10));
        var edit = new RefinementEdit(doc, [Way]);
        if (split)
            edit.SplitHere(new(25, 11), 2);
        else
            edit.DeleteSegment(2);
        RoundTrip(doc, () => edit.Apply());
        var next = doc.Items[edit.Focus[1]];
        Assert.Equal("path", next.Get("highway"));
        Assert.Equal(split, doc.Items[Way].Nodes[^1] == next.Nodes[0]);
        if (split)
            Assert.Equal(new Point(25, 10), doc.Items[Key.N(next.Nodes[0])].Position);
    }

    [Fact]
    public void SimplificationPreservesTaggedAndSharedNodes()
    {
        var doc = new Document();
        var line = Map(new(10, 10), new(15, 10), new(20, 10), new(25, 10), new(30, 10));
        doc.Merge(line.Items.Values.Where(f => f.Key != Key.N(3)));
        doc.Merge([
            new(Key.N(3), 2, new(20, 10), [], new() { ["barrier"] = "gate" }),
            new(Other, 1, default, [4, 5]),
        ]);
        var edit = new RefinementEdit(doc, [Way]);
        edit.Simplify(1);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(new long[] { 1, 3, 4, 5 }, doc.Items[Way].Nodes);
        Assert.Null(doc.Find(Key.N(2)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OffsetCreatesIndependentCopyOrMovesAnEdge(bool parallel)
    {
        var doc = Map(new(10, 10), new(30, 10), new(30, 30));
        var edit = new RefinementEdit(doc, [Way]);
        var preview = new RefinementEdit(doc, [Way], true);
        var outline = preview.Offset(1, new(20, 15), parallel, false);
        if (parallel)
            Assert.False(preview.HasChanges);
        var path = edit.Offset(1, new(20, 15), parallel, false);
        Assert.Equal(outline, path);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(new Point(10, 15), path[0]);
        Assert.Equal(new Point(parallel ? 25 : 30, 15), path[1]);
        Assert.Equal(parallel, edit.Focus[0] != Way);
        if (parallel)
            Assert.Empty(doc.Items[Way].Nodes.Intersect(doc.Items[edit.Focus[0]].Nodes));
    }

    [Fact]
    public void ExtrudeAddsReturnEdgesWithoutMovingExistingVertices()
    {
        var doc = Map(new(10, 10), new(30, 10));
        var edit = new RefinementEdit(doc, [Way]);
        edit.Offset(1, new(20, 15), false, true);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(4, doc.Items[Way].Nodes.Length);
        Assert.Equal(new Point(10, 10), doc.Items[Key.N(1)].Position);
    }

    [Theory]
    [InlineData(false, false, 3)]
    [InlineData(true, false, 4)]
    [InlineData(false, true, 2)]
    public void AccuracyEditsOneVertex(bool insert, bool remove, int length)
    {
        var doc = Map(new(10, 10), new(20, 10), new(30, 10));
        var edit = new RefinementEdit(doc, [Way]);
        edit.Refine(new(19, 12), insert, remove);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(length, doc.Items[Way].Nodes.Length);
        if (!insert && !remove)
            Assert.Equal(new Point(19, 12), doc.Items[Key.N(2)].Position);
    }

    [Fact]
    public void AccuracyUsesThePreviewedVertexWhenThePointerIsEquidistant()
    {
        var doc = Map(new(10, 10), new(20, 10), new(30, 10));
        var cursor = new Point(15, 12);
        var preview = RefinementEdit.NearestVertex(doc.Index.Shapes[Way].Points, cursor);
        Assert.Equal(0, preview);
        var edit = new RefinementEdit(doc, [Way]);
        edit.Refine(cursor, false, false);
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(cursor, doc.Items[Key.N(doc.Items[Way].Nodes[preview])].Position);
        Assert.Equal(new Point(20, 10), doc.Items[Key.N(2)].Position);
    }

    [Fact]
    public void ArcKeepsControlPointsOnCircle()
    {
        var doc = Map(new(10, 20), new(20, 10), new(30, 20));
        var edit = new GeometryEdit(doc, [Way]);
        edit.Arc();
        RoundTrip(doc, () => edit.Apply());
        Assert.Contains(2L, doc.Items[Way].Nodes);
        Assert.True(doc.Items[Way].Nodes.Length > 3);
        foreach (var id in doc.Items[Way].Nodes)
            Assert.Equal(10, Geometry.Length(doc.Items[Key.N(id)].Position - new Point(20, 20)), 7);
    }

    [Fact]
    public void DistributeAndAngleSnap()
    {
        var doc = Map(new(10, 10), new(15, 11), new(30, 10));
        var edit = new GeometryEdit(doc, [Way]);
        edit.Distribute();
        RoundTrip(doc, () => edit.Apply());
        Assert.Equal(new Point(20, 10), doc.Items[Key.N(2)].Position);
        var snapped = FeatureEdit.AngleSnap(new(10, 10), new(15, 16), 0);
        Assert.Equal(snapped.X, snapped.Y, 8);
    }

    [Fact]
    public void DuplicateAndPasteTagsEachUseOneBatch()
    {
        var doc = Map(new(10, 10), new(20, 10));
        var source = GeometryCopy.Capture(doc, [Way]);
        Key[] pasted = [];
        RoundTrip(doc, () => pasted = source.Paste(doc, new(35, 10), "clipboard"));
        var copy = pasted[0];
        Assert.NotEqual(Way, copy);
        var tags = new TagSelection(doc, [Way, copy]);
        tags.Commit(doc, new Dictionary<string, string?> { ["surface"] = "gravel" }, "tags");
        Assert.Equal(2, doc.UndoCount);
        doc.History(false);
        Assert.All(tags.Features, f => Assert.Empty(doc.Items[f.Key].Get("surface")));
        doc.History(true);
        Assert.All(tags.Features, f => Assert.Equal("gravel", doc.Items[f.Key].Get("surface")));
    }
}

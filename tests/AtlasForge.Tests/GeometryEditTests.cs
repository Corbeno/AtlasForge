namespace AtlasForge.Tests;

public class GeometryEditTests
{
    static readonly Key Line = new(Kind.Way, 10);
    static readonly Key Other = new(Kind.Way, 11);

    static Document Map()
    {
        var doc = new Document();
        doc.Merge([
            new(Key.N(1), 1, new(10, 10), [], null),
            new(Key.N(2), 1, new(20, 11), [], null),
            new(Key.N(3), 1, new(30, 10), [], null),
            new(Key.N(4), 1, new(20, 30), [], null),
            new(Line, 3, default, [1, 2, 3], new() { { "highway", "path" } }),
            new(Other, 4, default, [2, 4], null),
        ]);
        return doc;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ContinuedStrokeUsesOriginalStyleAndKeepsDashesAligned(bool prepend)
    {
        var doc = Map();
        var original = doc.Index.Shapes[Line];
        var endpoint = doc.Items[Key.N(prepend ? 1 : 3)];
        var step = new Point(prepend ? -8 : 8, 0);
        var next = doc.Node(endpoint.Position + step);
        var length = EditingPlugin.PathLength(original.Points);
        var preview = EditingPlugin
            .BuildLinePreview([endpoint, next], next.Position + step, original, prepend, length, s =>
            {
                Assert.Same(original, s);
                return Cartography.Default(s, default) with
                {
                    Stroke = new PenStyle(0x112233, 4, 0x334455, 7, 6),
                };
            })!
            .Value;
        var lines = preview.Mesh.Lines;
        Assert.Equal(4, lines.Length);
        Assert.Equal(Mesh.Rgb(0x334455), lines[0].Color);
        Assert.Equal(7, lines[1].Width);
        Assert.Equal(Mesh.Rgb(0x112233), lines[2].Color);
        Assert.Equal(6, lines[3].Dash);
        Assert.Equal(prepend ? -16 : length, lines[2].Distance);
        Assert.Equal(prepend ? -8 : length + 8, lines[3].Distance);
        Assert.True(lines[2].X < lines[2].X2);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public void NewDraftMatchesSavedUntaggedMeshThroughCursor()
    {
        var doc = Map();
        var points = new[] { Key.N(1), Key.N(2), Key.N(3) }.Select(k => doc.Items[k]).ToArray();
        var way = doc.Items[Line] with { Tags = Feature.Empty };
        var shape = doc.Index.Shapes[Line] with { Data = way };
        FeatureStyle Style(Shape s) => Cartography.Default(s, default);
        var preview = EditingPlugin
            .BuildLinePreview(points[..2], points[2].Position, null, false, 0, Style)!
            .Value;
        var saved = Mesh.Build(preview.Cell, [shape], Style);
        Assert.Equal(saved.Lines, preview.Mesh.Lines);
        Assert.Equal(saved.Starts, preview.Mesh.Starts);
        Assert.Null(EditingPlugin.BuildLinePreview([points[0]], points[0].Position, null, false, 0, Style));
    }

    [Fact]
    public void MovingAcrossCellsReplacesPickAndRenderEntriesWithoutChangingSnapshots()
    {
        var doc = Map();
        var key = Key.N(1);
        var original = doc.Index.Shapes[key];
        var snapshot = doc.Index.CellShapes(original.Bucket);
        var destination = new Point(320, 240);
        doc.Commit([original.Data with { Position = destination }]);
        var moved = doc.Index.Shapes[key];
        Assert.Same(original, Assert.Single(snapshot, s => s.Data.Key == key));
        Assert.DoesNotContain(doc.Index.CellShapes(original.Bucket), s => s.Data.Key == key);
        Assert.Same(moved, Assert.Single(doc.Index.CellShapes(moved.Bucket), s => s.Data.Key == key));
        Assert.Null(doc.Index.Pick(original.Data.Position, 1, nodesOnly: true));
        Assert.Same(moved, doc.Index.Pick(destination, 1, nodesOnly: true));
        Assert.Single(doc.Index.Intersecting(moved.Box.Inflate(1)), s => s.Data.Key == Line);
        doc.History(false);
        Assert.Null(doc.Index.Pick(destination, 1, nodesOnly: true));
        Assert.Same(doc.Index.Shapes[key], doc.Index.Pick(original.Data.Position, 1, nodesOnly: true));
    }

    [Fact]
    public void MovingWayReplacesItsNodesAndConnectedWaysUntilCancelled()
    {
        var doc = Map();
        var nodes = new FeatureEdit(doc, [Line, Key.N(2)]).Nodes();
        var cell = doc.Index.Shapes[Line].Bucket;
        doc.Index.TakeDirty();
        using (var move = new Motion(doc, nodes))
        {
            Assert.Equal(cell, Assert.Single(doc.Index.TakeDirty()));
            Assert.Equal(Key.N(4), Assert.Single(doc.Index.CellShapes(cell)).Data.Key);
            Assert.Equal(2, move.Ways.Count);
            move.Update(p => p + new Point(2, 5));
            move.Update(p => new Point(-p.Y, p.X));
            Assert.Equal(3, move.Positions.Count);
            Assert.Equal(new Point(-11, 20), move.Positions[2]);
            Assert.False(move.Positions.ContainsKey(4));
            Assert.Equal(new Point(20, 11), doc.Items[Key.N(2)].Position);
            Assert.Empty(doc.Index.Dirty);
        }
        Assert.Equal(cell, Assert.Single(doc.Index.TakeDirty()));
        Assert.Equal(6, doc.Index.CellShapes(cell).Length);
        Assert.Equal(0, doc.UndoCount);
    }

    [Fact]
    public void DraggedJunctionMatchesCommittedGeometryWithoutChangingTheDocument()
    {
        var doc = Map();
        var node = doc.Items[Key.N(2)];
        var destination = new Point(25, 17);
        Mesh Build(Cell cell, Shape[] shapes) =>
            Mesh.Build(cell, shapes, s => Cartography.Default(s, default));
        using var move = new Motion(doc, [node]);
        move.Update(_ => destination);
        var (cell, preview) = move.Preview(Build)!.Value;
        Assert.Same(preview, move.Preview(Build)!.Value.Mesh);
        Assert.Same(node, doc.Items[node.Key]);
        var expected = Map();
        expected.Commit([node with { Position = destination }]);
        var saved = Build(
            cell,
            [expected.Index.Shapes[node.Key], .. move.Ways.Select(w => expected.Index.Shapes[w.Data.Key])]
        );
        Assert.Equal(saved.Lines, preview.Lines);
        Assert.Equal(saved.Starts, preview.Starts);
        move.Update(p => p);
        Assert.NotSame(preview, move.Preview(Build)!.Value.Mesh);
    }

    [Fact]
    public void MovingBoundaryKeepsRelationFillAndLeavesCoincidentNodesAlone()
    {
        var doc = Map();
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        var ring = new Key(Kind.Way, 12);
        var group = new Key(Kind.Relation, 13);
        doc.Merge([
            new(ring, 1, default, [1, 3, 4, 1]),
            new(
                group,
                1,
                default,
                [],
                new() { ["type"] = "multipolygon", ["natural"] = "wood" },
                [new(ring, "outer")]
            ),
            new(Key.N(5), 1, doc.Items[Key.N(1)].Position, []),
        ]);
        using var move = new Motion(doc, [doc.Items[Key.N(1)]]);
        var target = new Point(7, 8);
        move.Update(_ => target);
        var preview = move.Preview(
            (cell, shapes) =>
            {
                var area = Assert.Single(shapes.OfType<MultipartShape>());
                Assert.Contains(target, area.Rings.Single());
                return Mesh.Build(cell, shapes, s => Cartography.Default(s, default));
            }
        )!.Value.Mesh;
        Assert.NotEmpty(preview.Fills);
        Assert.Same(MapPatterns.Trees, Assert.Single(preview.AreaLayers).Pattern);
        Assert.Equal(new Point(10, 10), doc.Items[Key.N(5)].Position);
    }

    [Fact]
    public void DragTargetsExcludeOwnWaysAndPreferNodesOverCloserEdges()
    {
        var doc = Map();
        var service = new SnappingPlugin();
        SnapTarget? Drag(Point point)
        {
            var query = new SnapQuery(point, 2, Moving: Key.N(1));
            return SnapTarget.Resolve(doc, query, service.Find(doc, query));
        }
        Assert.Null(Drag(new(15, 10)));
        Assert.Null(Drag(new(10, 10)));
        Assert.Null(Drag(new(20, 11)));
        Assert.Null(service.Find(doc, new(new(20, 20), 2, Extending: Other)));
        Assert.Null(service.Find(doc, new(new(20, 20), 2, NodesOnly: true)));
        Assert.Null(service.Find(doc, new(new(20, 20), 2, Avalonia.Input.KeyModifiers.Alt)));
        Assert.Equal(Key.N(4), Drag(new(20, 29))?.Shape.Data.Key);
        var edge = Drag(new(21, 20))!;
        Assert.Equal(new Point(20, 20), edge.Position);
        Assert.Equal(new long[] { 2, 1, 4 }, edge.Insert(doc.Items[Key.N(1)]).Nodes);
        Assert.True(edge.MatchesEdge(doc));
        doc.Commit([doc.Items[Key.N(4)] with { Position = new(21, 30) }]);
        Assert.False(edge.MatchesEdge(doc));
    }

    [Fact]
    public void EditingUsesReplacementSnapAndValidatesTargetsBeforeInserting()
    {
        var doc = Map();
        var query = new SnapQuery(new(20, 29), 2);
        var custom = new SnapHit(Other, new(20, 28), 1);
        var hit = SnapTarget.Resolve(doc, query, custom)!;
        Assert.Equal(new Point(20, 28), hit.Position);
        Assert.Equal(new long[] { 2, -100, 4 }, hit.Insert(new(Key.N(-100), 0, hit.Position, [])).Nodes);
        Assert.Null(SnapTarget.Resolve(doc, query, null));
        Assert.Null(SnapTarget.Resolve(doc, query with { Extending = Other }, custom));
        Assert.Null(SnapTarget.Resolve(doc, query with { Moving = Key.N(4) }, custom));
        Assert.Null(SnapTarget.Resolve(doc, query, new(Other, new(21, 29), 1)));
        Assert.Null(SnapTarget.Resolve(doc, query, new(Other, new(20, 29), 2)));
    }

    [Fact]
    public void DraftConnectionsFollowEdgeOrderInOneUndoStep()
    {
        var doc = Map();
        var far = doc.Node(new(20, 25));
        var near = doc.Node(new(20, 15));
        var way = doc.Way([far.Key.Id, near.Key.Id], false);
        var service = new SnappingPlugin();
        SnapTarget Find(Feature node)
        {
            var query = new SnapQuery(node.Position, 2);
            return SnapTarget.Resolve(doc, query, service.Find(doc, query))!;
        }
        var changes = SnapTarget.InsertDraft([(far, Find(far)), (near, Find(near))]);
        Assert.Equal(2, doc.Items[Other].Nodes.Length);
        doc.Commit([far, near, way, .. changes]);
        Assert.Equal(new long[] { 2, near.Key.Id, far.Key.Id, 4 }, doc.Items[Other].Nodes);
        doc.History(false);
        Assert.Null(doc.Find(way.Key));
        Assert.Equal(new long[] { 2, 4 }, doc.Items[Other].Nodes);
    }

    [Theory]
    [InlineData(10, 0)]
    [InlineData(5, 5)]
    public void CombineAreasUnionsTheOutlineAndAbsorbsPoints(int x, int y)
    {
        var doc = new Document();
        doc.Merge([
            new(Key.N(1), 1, new(0, 0), [], null),
            new(Key.N(2), 1, new(10, 0), [], null),
            new(Key.N(3), 1, new(10, 10), [], null),
            new(Key.N(4), 1, new(0, 10), [], null),
            new(Key.N(5), 1, new(x, y), [], null),
            new(Key.N(6), 1, new(x + 10, y), [], null),
            new(Key.N(7), 1, new(x + 10, y + 10), [], null),
            new(Key.N(8), 1, new(x, y + 10), [], null),
            new(Key.N(9), 1, new(3, 3), [], new() { { "name", "Depot" } }),
            new(Key.N(12), 1, new(4, 0), [], new() { { "entrance", "yes" } }),
            new(Line, 1, default, [1, 12, 2, 3, 4, 1], new() { { "building", "yes" } }),
            new(Other, 1, default, [5, 6, 7, 8, 5], new() { { "building", "yes" }, { "height", "9" } }),
        ]);
        Key[] keys = [Key.N(9), Line, Other];
        var menu = new MenuSelection(doc, keys);
        Assert.Equal(2, menu.Areas);
        Assert.Equal(1, menu.Nodes);
        Assert.False(doc.Dirty);
        var edit = new TopologyEdit(doc, keys);
        edit.Combine();
        edit.Apply();
        Assert.Equal(Line, Assert.Single(edit.Focus));
        var way = doc.Items[Line];
        Assert.True(way.Closed);
        Assert.Contains(12L, way.Nodes);
        Assert.Equal("Depot", way.Get("name"));
        Assert.Equal("9", way.Get("height"));
        Assert.Equal("yes", way.Get("building"));
        Assert.Equal(y == 0 ? 6 : 10, way.Nodes.Length);
        Assert.Null(doc.Find(Other));
        Assert.Null(doc.Find(Key.N(9)));
        Assert.All(doc.Items.Keys.Where(k => k.Type == Kind.Node), k => Assert.Contains(k.Id, way.Nodes));
        doc.History(false);
        Assert.False(doc.Dirty);
        Assert.Equal(12, doc.Items.Count);
    }

    [Fact]
    public void CombineTransfersPointTagsAndProtectsSharedVertices()
    {
        var doc = Map();
        doc.Merge([new(Key.N(5), 1, new(10, 12), [], new() { { "name", "Trail" } })]);
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [Line, Key.N(2)]).Combine());
        var edit = new TopologyEdit(doc, [Key.N(5), Line, Key.N(1)]);
        edit.Combine();
        edit.Apply();
        Assert.Null(doc.Find(Key.N(5)));
        Assert.Null(doc.Find(Key.N(1)));
        Assert.Equal(new Point(10, 10), doc.Items[Key.N(doc.Items[Line].Nodes[0])].Position);
        Assert.Equal("Trail", doc.Items[Line].Get("name"));
        Assert.Equal("path", doc.Items[Line].Get("highway"));
    }

    [Fact]
    public void CombineBlocksConflictsBeforeStagingChanges()
    {
        var doc = Map();
        doc.Merge([
            new(Key.N(5), 1, new(10, 12), [], new() { { "highway", "crossing" }, { "name", "East" } }),
            new(Key.N(6), 1, new(11, 12), [], new() { { "highway", "crossing" }, { "name", "West" } }),
        ]);
        Key[] selection = [Line, Key.N(5), Key.N(6)];
        var menu = new MenuSelection(doc, selection);
        Assert.True(menu.Complete);
        Assert.Equal(2, menu.Nodes);
        var edit = new TopologyEdit(doc, selection);
        var message = Assert.Throws<InvalidOperationException>(edit.Combine).Message;
        Assert.Contains("highway — “path”, “crossing”", message);
        Assert.Contains("name — “East”, “West”", message);
        Assert.Equal(1, message.Split("crossing").Length - 1);
        Assert.False(edit.HasChanges);
        Assert.False(doc.Dirty);
    }

    [Fact]
    public void RotatedRingSquaresAcrossStartAndKeepsCollinearVertices()
    {
        Point[] points = [new(5, 0.2), new(10, 0), new(10.1, 6), new(0, 6.2), new(0, 0)];
        var rotated = points.Select(p => new Point(8000000, 8000000) + Geometry.Rotate(p, 0.83)).ToArray();
        var result = Geometry.Square(rotated, true);
        var edge = result[1] - result[0];
        var next = result[2] - result[1];
        var first = result[0] - result[4];
        Assert.InRange(Math.Abs(edge.X * next.X + edge.Y * next.Y), 0, 1e-6);
        Assert.InRange(Math.Abs(edge.X * first.Y - edge.Y * first.X), 0, 1e-6);
        Assert.All(result.Zip(rotated), pair => Assert.True(Geometry.Length(pair.First - pair.Second) < 0.3));
        Assert.Equal(result, Geometry.Square(result, true));
    }

    static Document Outline(params Point[] points)
    {
        var doc = new Document();
        doc.Merge(points.Select((p, i) => new Feature(Key.N(i + 1), 1, p, [], null)));
        doc.Merge([
            new(
                Line,
                1,
                default,
                [.. points.Select((_, i) => (long)i + 1), 1],
                new() { { "building", "yes" } }
            ),
        ]);
        return doc;
    }

    static void Square(Document doc, Key key)
    {
        var edit = new GeometryEdit(doc, [key]);
        edit.Reshape(ReshapeMode.Square);
        edit.Apply();
    }

    [Fact]
    public void RepeatedSquareKeepsOneUndoStepAndTheExactSamePositions()
    {
        var doc = Outline(new(100, 100), new(152, 102), new(150, 134), new(99, 132));
        var original = doc.Index.Shapes[Line].Points;
        Square(doc, Line);
        var squared = doc.Index.Shapes[Line].Points;
        Assert.NotEqual(original, squared);
        var state = doc.State;
        for (int i = 0; i < 10; i++)
            Square(doc, Line);
        Assert.Equal<Point>(squared, doc.Index.Shapes[Line].Points);
        Assert.Equal(state, doc.State);
        Assert.Equal(1, doc.UndoCount);
        doc.History(false);
        Assert.Equal<Point>(original, doc.Index.Shapes[Line].Points);
    }

    [Fact]
    public void DeleteWayRemovesTaggedVerticesButKeepsSharedAndRelationNodes()
    {
        var doc = Map();
        var tagged = doc.Items[Key.N(1)] with
        {
            Tags = new Dictionary<string, string>() { { "name", "End" } },
        };
        doc.Commit([tagged]);
        doc.Merge([new(new(Kind.Relation, 12), 1, default, [], null, [new(Key.N(3), "stop")])]);
        var edit = new FeatureEdit(doc, [Line]);
        edit.Delete();
        edit.Apply();
        Assert.Null(doc.Find(Line));
        Assert.Null(doc.Find(tagged.Key));
        Assert.False(doc.Index.Shapes.ContainsKey(tagged.Key));
        Assert.NotNull(doc.Find(Key.N(2)));
        Assert.NotNull(doc.Find(Key.N(3)));
        doc.History(false);
        Assert.Equal("End", doc.Items[tagged.Key].Get("name"));
        Assert.True(doc.Index.Shapes.ContainsKey(Line));
        doc.History(true);
        Assert.Equal(2, doc.Removed.Count);
    }

    [Fact]
    public void DeletingAllWaysAlsoRemovesTheirCommonVertex()
    {
        var doc = Map();
        var edit = new FeatureEdit(doc, [Line, Other]);
        edit.Delete();
        edit.Apply();
        Assert.Empty(doc.Items);
        Assert.Empty(doc.Index.Shapes);
        doc.History(false);
        Assert.Equal(6, doc.Items.Count);
    }

    [Fact]
    public void SquareIgnoresAnIndividualCorner()
    {
        var doc = Outline(new(100, 100), new(152, 102), new(150, 134), new(99, 132));
        Square(doc, Key.N(2));
        Assert.Equal(new Point(152, 102), doc.Items[Key.N(2)].Position);
        Assert.Equal(0, doc.UndoCount);
    }

    [Fact]
    public void NarrowTipMustNotFoldOntoTheAdjacentWall()
    {
        // Vertices from the reported outline, including the thin upward projection.
        Point[] ring = [new(183, 327), new(283, 335), new(319, 130), new(288, 467), new(171, 456)];
        for (int start = 0; start < ring.Length; start++)
        {
            var doc = Outline([.. ring[start..], .. ring[..start]]);
            Square(doc, Line);
            Assert.Equal(0, doc.UndoCount);
            Assert.False(doc.Dirty);
        }
    }

    [Fact]
    public void DiagonalAndCrossingEdgesAreLeftAlone()
    {
        Point[] chamfer = [new(0, 0), new(90, 2), new(100, 12), new(100, 60), new(0, 60)];
        Assert.Equal(chamfer, Geometry.Square(chamfer, true));
        Point[] crossing = [new(0, 0), new(100, 2), new(100, 50), new(50, 50), new(50, -20)];
        Assert.Equal(crossing, Geometry.Square(crossing, false));
    }

    [Fact]
    public void ConcaveOutlineKeepsItsInsideCorner()
    {
        Point[] outline = [new(0, 0), new(80, 2), new(81, 30), new(30, 31), new(31, 80), new(0, 80)];
        var result = Geometry.Square(outline, true);
        Assert.NotEqual(outline, result);
        Assert.Equal(result, Geometry.Square(result, true));
        Assert.All(result.Zip(outline), pair => Assert.True(Geometry.Length(pair.First - pair.Second) < 3));
    }

    [Fact]
    public void SplitRingProducesOpenEdgesAndPreservesAreaTagsOnRelation()
    {
        var doc = Map();
        doc.Commit([
            doc.Items[Line] with
            {
                Nodes = [1, 2, 3, 4, 1],
                Tags = new Dictionary<string, string>() { { "building", "yes" } },
            },
        ]);
        var edit = new TopologyEdit(doc, [Line, Key.N(2), Key.N(4)]);
        edit.Split();
        edit.Apply();
        var relation = Assert.Single(doc.Items.Values, f => f.Key.Type == Kind.Relation);
        Assert.Equal("multipolygon", relation.Get("type"));
        Assert.Equal("yes", relation.Get("building"));
        Assert.Equal(2, relation.Members!.Length);
        Assert.All(relation.Members, m =>
        {
            Assert.Equal("outer", m.Role);
            Assert.False(doc.Items[m.Ref].Closed);
            Assert.Equal(3, doc.Items[m.Ref].Nodes.Length);
        });
        doc.History(false);
        Assert.True(doc.IsArea(doc.Items[Line]));
        Assert.Empty(doc.Users(Line));
    }

    [Fact]
    public void CombineComparesOneWayTagsAfterOrientingTheLines()
    {
        var doc = Map();
        doc.Commit([
            new(Line, 3, default, [1, 2], new() { ["oneway"] = "yes" }),
            new(Other, 4, default, [3, 2], new() { ["oneway"] = "-1" }),
        ]);
        var edit = new TopologyEdit(doc, [Line, Other]);
        edit.Combine();
        edit.Apply();
        Assert.Equal(new long[] { 1, 2, 3 }, doc.Items[Line].Nodes);
        Assert.Equal("yes", doc.Items[Line].Get("oneway"));
    }

    [Fact]
    public void CombineNestedAreasKeepsTheInnerBoundary()
    {
        var doc = Map();
        doc.Commit([
            doc.Items[Line] with
            {
                Nodes = [1, 3, 4, 1],
                Tags = new Dictionary<string, string>() { { "building", "yes" } },
            },
            doc.Items[Other] with
            {
                Nodes = [5, 6, 7, 5],
                Tags = new Dictionary<string, string> { ["building"] = "garage" },
            },
            new(Key.N(5), 1, new(19, 13), [], null),
            new(Key.N(6), 1, new(21, 13), [], null),
            new(Key.N(7), 1, new(20, 15), [], null),
        ]);
        var edit = new TopologyEdit(doc, [Other, Line]);
        edit.Combine();
        edit.Apply();
        var relation = doc.Items[Assert.Single(doc.Users(Line))];
        Assert.Contains(new Member(Other, "inner"), relation.Members!);
        Assert.Contains(new Member(Line, "outer"), relation.Members!);
        Assert.Equal("yes", relation.Get("building"));
        Assert.Equal("garage", doc.Items[Other].Get("building"));
    }

    [Fact]
    public void CircularizeDensifiesAndRestoresTheOriginalRing()
    {
        var doc = Map();
        doc.Commit([doc.Items[Line] with { Nodes = [1, 3, 4, 1] }]);
        var edit = new GeometryEdit(doc, [Line]);
        edit.Reshape(ReshapeMode.Circularize);
        edit.Apply();
        var way = doc.Items[Line];
        Assert.True(way.Closed);
        Assert.True(way.Nodes.Length >= 21);
        Assert.Contains(4L, way.Nodes);
        doc.History(false);
        Assert.Equal(6, doc.Items.Count);
    }

    [Fact]
    public void CombiningFromTheMiddleKeepsDirectionAndRejectsBranches()
    {
        var doc = new Document();
        var middle = new Key(Kind.Way, 20);
        var branch = new Key(Kind.Way, 30);
        doc.Merge(Enumerable.Range(1, 5).Select(i => new Feature(Key.N(i), 1, new(i, 10), [])));
        doc.Merge([
            new(Line, 1, default, [2, 1]),
            new(middle, 1, default, [2, 3]),
            new(Other, 1, default, [4, 3]),
            new(branch, 1, default, [2, 5]),
        ]);
        Assert.Throws<InvalidOperationException>(() =>
            new TopologyEdit(doc, [middle, Other, Line, branch]).Combine()
        );
        var join = new TopologyEdit(doc, [middle, Other, Line]);
        join.Combine();
        join.Apply();
        Assert.Equal(new long[] { 1, 2, 3, 4 }, doc.Items[middle].Nodes);
        Assert.Equal(new long[] { 2, 5 }, doc.Items[branch].Nodes);
        doc.History(false);
        Assert.Equal(new long[] { 4, 3 }, doc.Items[Other].Nodes);
    }

    [Fact]
    public void DeleteSeveralVerticesOfOneWayInOneUndoStep()
    {
        var doc = Map();
        doc.Commit([doc.Items[Line] with { Nodes = [1, 2, 3, 4] }]);
        var edit = new FeatureEdit(doc, [Key.N(1), Key.N(3)]);
        edit.Delete();
        edit.Apply();
        Assert.Equal(new long[] { 2, 4 }, doc.Items[Line].Nodes);
        doc.History(false);
        Assert.Equal(new long[] { 1, 2, 3, 4 }, doc.Items[Line].Nodes);
    }

    [Fact]
    public void SplitAndRecombineKeepTagsAndHistory()
    {
        var doc = Map();
        var split = new TopologyEdit(doc, [Key.N(2)]);
        split.Split();
        split.Apply();
        Assert.Equal(2, split.Focus.Count);
        Assert.Equal("path", doc.Items[split.Focus[1]].Get("highway"));
        Assert.Equal(3, doc.Users(Key.N(2)).Count());
        var join = new TopologyEdit(doc, split.Focus);
        join.Combine();
        join.Apply();
        Assert.Equal(new long[] { 1, 2, 3 }, doc.Items[Line].Nodes);
        Assert.Empty(doc.Removed);
        doc.History(false);
        Assert.Equal(3, doc.Users(Key.N(2)).Count());
        doc.History(false);
        Assert.False(doc.Dirty);
        Assert.Equal(0, doc.Changes);
        doc.History(true);
        doc.History(true);
        Assert.Equal(2, doc.Users(Key.N(2)).Count());
    }

    [Fact]
    public void DisconnectedVertexGetsIndependentPositionAndUndoRestoresSharing()
    {
        var doc = Map();
        var edit = new TopologyEdit(doc, [Key.N(2), Other]);
        edit.Disconnect();
        edit.Apply();
        Assert.True(doc.Items[Other].Nodes[0] < 0);
        Assert.False(doc.Index.Shapes[Key.N(2)].Shared);
        doc.History(false);
        Assert.True(doc.Index.Shapes[Key.N(2)].Shared);
    }

    [Fact]
    public void CannotRemoveReferencesWithoutUpdatingEveryParent()
    {
        var doc = Map();
        Assert.Throws<InvalidOperationException>(() =>
            doc.CommitBatch([doc.Items[Line] with { Nodes = [1, 3] }], [doc.Items[Key.N(2)]])
        );
        Assert.Equal(0, doc.UndoCount);
        var edit = new FeatureEdit(doc, [Other, Key.N(2)]);
        edit.Delete();
        edit.Apply();
        Assert.Equal(new long[] { 1, 3 }, doc.Items[Line].Nodes);
        Assert.Equal(3, doc.Removed.Count);
        Assert.Contains(Key.N(4), doc.Removed.Keys);
        doc.History(false);
        Assert.Equal(2, doc.Users(Key.N(2)).Count());
    }

    [Fact]
    public void PasteDuplicatesSharedNodesOnlyOnceAndDropsPublishedRevisions()
    {
        var doc = new Document();
        var revision = new OsmRevision("Mapper", DateTimeOffset.UnixEpoch, 123);
        doc.Merge(Map().Items.Values.Select(f => f with { Revision = revision }));
        var copy = GeometryCopy.Capture(doc, [Line, Other]);
        var pasted = copy.Paste(doc, new(500, 500), "clipboard");
        Assert.All(doc.Items.Values.Where(f => f.Key.Id < 0), f => Assert.Null(f.Revision));
        var shared = doc.Items[pasted[0]].Nodes[1];
        Assert.True(shared < 0);
        Assert.Equal(shared, doc.Items[pasted[1]].Nodes[0]);
        Assert.Equal(6, doc.Changes);
        doc.History(false);
        Assert.Equal(6, doc.Items.Count);
    }

    [Fact]
    public void ClipboardKeepsOriginalGeometryAcrossDocumentsAndPastesOnlySelectedRoots()
    {
        var source = Map();
        var copy = GeometryCopy.Capture(source, [Key.N(2), Line]);
        source.Commit([source.Items[Key.N(2)] with { Position = new(400, 400) }]);
        var target = new Document();
        DocumentChange? change = null;
        target.Changed += value => change = value;
        var pasted = copy.Paste(target, copy.Center, "clipboard");

        Assert.Equal("clipboard", change?.Origin);
        Assert.Equal(2, pasted.Length);
        Assert.Equal(4, target.Items.Count);
        Assert.Equal(new Point(20, 11), target.Items[pasted[0]].Position);
        Assert.Equal(pasted[0].Id, target.Items[pasted[1]].Nodes[1]);
        Assert.Equal("path", target.Items[pasted[1]].Get("highway"));
        target.History(false);
        Assert.Empty(target.Items);
    }

    [Fact]
    public void ClipboardRejectsPartialAndOutOfBoundsGeometryWithoutEditing()
    {
        var source = Map();
        var partial = new Document();
        partial.Merge([source.Items[Line]]);
        Assert.Throws<InvalidOperationException>(() => GeometryCopy.Capture(partial, [Line]));
        var copy = GeometryCopy.Capture(source, [Line]);
        Assert.Throws<InvalidOperationException>(() => copy.Paste(partial, new(double.NaN, 10), "clipboard"));
        Assert.Single(partial.Items);
        Assert.False(partial.Dirty);
    }

    [Fact]
    public void StraightenUpdatesSharedWayAndUndoRestoresCoordinates()
    {
        var doc = Map();
        var edit = new GeometryEdit(doc, [Line]);
        edit.Reshape(ReshapeMode.Straighten);
        edit.Apply();
        Assert.Equal(new Point(20, 10), doc.Index.Shapes[Other].Points[0]);
        doc.History(false);
        Assert.Equal(new Point(20, 11), doc.Index.Shapes[Other].Points[0]);
    }

    [Fact]
    public void ConflictingTagsBlockMergeBeforeCommit()
    {
        var doc = Map();
        doc.Commit([
            doc.Items[Key.N(1)] with
            {
                Tags = new Dictionary<string, string>() { { "name", "A" } },
            },
            doc.Items[Key.N(3)] with
            {
                Tags = new Dictionary<string, string>() { { "name", "B" } },
            },
        ]);
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [Key.N(1), Key.N(3)]).Combine());
        Assert.Equal(1, doc.UndoCount);
        Assert.Equal(6, doc.Items.Count);
    }
}

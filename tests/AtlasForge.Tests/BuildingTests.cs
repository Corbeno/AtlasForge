namespace AtlasForge.Tests;

public class BuildingTests
{
    readonly Document doc = new();
    readonly Footprints session = new();
    readonly Dictionary<string, string> house = new() { { "building", "house" }, { "roof:shape", "gabled" } };

    static Point[] Rect(double x, double y, double w = 10, double h = 10) =>
        Walls.Rectangle(new(x, y), new(x + w, y), new(x + w, y + h));

    Feature Add(Point[] corners, bool merge = true)
    {
        var plan = session.Preview(doc, corners, house, merge)!;
        session.Stage(doc, plan, house).Commit();
        return doc.Items.Values.Where(f => f.Closed).MinBy(f => f.Key.Id)!;
    }

    [Fact]
    public void UnionRestoresBothOriginalFootprintsInOneStep()
    {
        var first = Add(Rect(10, 10));
        var second = Add(Rect(25, 10));
        var union = Add(Rect(18, 15));
        Assert.Single(doc.Items.Values, f => f.Closed);
        Assert.Equal("gabled", union.Get("roof:shape"));
        Assert.Equal(union.Nodes.Length, doc.Items.Count);
        doc.History(false);
        Assert.Equal(first, doc.Find(first.Key));
        Assert.Equal(second, doc.Find(second.Key));
        Assert.Equal(10, doc.Items.Count);
        doc.History(true);
        Assert.Equal(union, doc.Find(union.Key));
        Assert.Single(session.Preview(doc, Rect(17, 14), house, true)!.Joined);
    }

    [Fact]
    public void SharedWallsJoinButCornerContactAndGapsStaySeparate()
    {
        var first = Add(Rect(10, 10));
        var adjacent = Rect(20, 10);
        Assert.Empty(session.Preview(doc, adjacent, house, false)!.Joined);
        Assert.Empty(new Footprints().Preview(doc, adjacent, house, true)!.Joined);
        Assert.Empty(
            session
                .Preview(doc, adjacent, new Dictionary<string, string> { { "building", "garage" } }, true)!
                .Joined
        );
        Assert.Empty(session.Preview(doc, Rect(20.001, 10), house, true)!.Joined);
        Assert.Empty(session.Preview(doc, Rect(20, 20), house, true)!.Joined);
        Add(adjacent);
        Assert.Single(doc.Items.Values, f => f.Closed);
        doc.History(false);
        Assert.Equal(first, doc.Find(first.Key));
        Add(Rect(20, 12, 8, 4));
        Assert.Single(doc.Items.Values, f => f.Closed);
        doc.History(false);
        Assert.Equal(first, doc.Find(first.Key));
    }

    [Fact]
    public void PartialSharedWallOnRotatedBuildingJoinsAtMapScale()
    {
        var a = Mercator.Project(41.89, -87.62);
        var b = a + new Point(39.145, 3.223);
        var c = a + new Point(-2, 20);
        Add(Walls.Rectangle(a, b, c));
        var start = Shape.Closest(a + new Point(6, 1), a, b);
        var end = Walls.Along(start, a + new Point(28, 2), b - a);
        Add(Walls.Rectangle(start, end, start - new Point(0, 5)));
        var union = Assert.Single(doc.Items.Values, f => f.Closed);
        Assert.Equal(9, union.Nodes.Length);
    }

    [Fact]
    public void OnlyCurrentDocumentRectanglesWithIdenticalTagsQualify()
    {
        var first = Add(Rect(10, 10));
        var overlap = Rect(14, 14);
        Assert.Empty(session.Preview(doc, overlap, house, false)!.Joined);
        Assert.Empty(new Footprints().Preview(doc, overlap, house, true)!.Joined);
        var other = new Dictionary<string, string>(house) { { "name", "A" } };
        Assert.Empty(session.Preview(doc, overlap, other, true)!.Joined);
        other.Remove("name");
        other["roof:shape"] = "flat";
        Assert.Empty(session.Preview(doc, overlap, other, true)!.Joined);
        var shared = doc.Way([first.Nodes[0], first.Nodes[1]], false);
        doc.Commit([shared]);
        Assert.Empty(session.Preview(doc, overlap, house, true)!.Joined);
        doc.History(false);
        var node = doc.Find(Key.N(first.Nodes[0]))!;
        doc.Commit([node with { Tags = new Dictionary<string, string> { { "entrance", "yes" } } }]);
        Assert.Empty(session.Preview(doc, overlap, house, true)!.Joined);
        doc.History(false);
        Assert.Single(session.Preview(doc, overlap, house, true)!.Joined);
    }

    [Fact]
    public void CourtyardIsNeverFilledSilently()
    {
        Add(Rect(10, 10, 30, 5));
        Add(Rect(10, 12, 5, 25));
        Add(Rect(35, 12, 5, 25));
        Assert.Null(session.Preview(doc, Rect(10, 35, 30, 5), house, true));
        Assert.Single(doc.Items.Values, f => f.Closed);
    }

    [Fact]
    public void FirstCornerPrefersVerticesThenProjectsOntoNearbyBuildingEdges()
    {
        var building = Add(Walls.Rectangle(new(100, 100), new(200, 150), new(180, 190)));
        Assert.Equal(new Point(100, 100), Walls.SnapPosition(doc.Index, new(106, 103), 1));
        Assert.Equal(new Point(150, 125), Walls.SnapPosition(doc.Index, new(148, 129), 1));
        Assert.Null(Walls.SnapPosition(doc.Index, new(148, 129), 3));
        Assert.Null(Walls.SnapPosition(doc.Index, new(80, 90), 1));
        doc.Commit([
            building with
            {
                Tags = new Dictionary<string, string> { { "landuse", "residential" } },
            },
        ]);
        Assert.Null(Walls.SnapPosition(doc.Index, new(106, 103), 1));
    }

    [Fact]
    public void WallEndPrefersExactCornerOverParallelAlignmentAndSkipsStart()
    {
        Add(Rect(100, 100, 100, 60));
        var start = new Point(100, 100);
        Assert.Equal(new Point(200, 100), Walls.Snap(doc.Index, start, new(195, 104), 1));
        Assert.Equal(new Point(200, 160), Walls.Snap(doc.Index, start, new(197, 156), 1));
        Assert.Equal(new Point(195, 100), Walls.Snap(doc.Index, start, new(195, 104), 2));
        Assert.Null(Walls.Snap(doc.Index, start, new(103, 104), 1));
    }

    [Fact]
    public void AlignedWallSnapsWhenOnlyTheProjectedEndpointReachesTheCorner()
    {
        Add(Rect(100, 100, 100, 360));
        var start = new Point(200, 460);
        Assert.Equal(new Point(200, 100), Walls.Snap(doc.Index, start, new(224, 106), 1));
        Assert.Equal(new Point(200, 112), Walls.Snap(doc.Index, start, new(224, 112), 1));
    }

    [Fact]
    public void NearbyWallSuppliesOnlyItsDirectionAtAnyZoom()
    {
        var building = Add(Walls.Rectangle(new(100, 100), new(200, 110), new(196, 150)));
        var start = new Point(120, 97);
        var end = new Point(180, 97);
        var aligned = Walls.Snap(doc.Index, start, end, 1);
        Assert.NotNull(aligned);
        Assert.Equal(0.1, (aligned.Value.Y - start.Y) / (aligned.Value.X - start.X), 8);
        Assert.Null(Walls.Snap(doc.Index, start, end, 3));
        Assert.Null(Walls.Snap(doc.Index, start, new(170, 135), 1));
        Assert.Null(Walls.Snap(doc.Index, start, new(121, 97), 1));
        Assert.NotNull(Walls.Snap(doc.Index, new(180, 113), new(120, 110), 1));
        doc.Commit([
            building with
            {
                Tags = new Dictionary<string, string> { { "landuse", "residential" } },
            },
        ]);
        Assert.Null(Walls.Snap(doc.Index, start, end, 1));
    }

    [Fact]
    public void BoundsQueryIncludesCrossingLinesAndNodesOnce()
    {
        var a = doc.Node(new(10, 20));
        var b = doc.Node(new(140, 20));
        var c = doc.Node(new(32, 20));
        var line = doc.Way([a.Key.Id, b.Key.Id], false);
        doc.Commit([a, b, c, line]);
        var matches = doc.Index.Intersecting(new Rect(32, 19, 32, 2)).Select(s => s.Data.Key).ToArray();
        Assert.Equal(2, matches.Length);
        Assert.Contains(c.Key, matches);
        Assert.Contains(line.Key, matches);
    }

    [Fact]
    public void ClosingSnapUsesScreenDistanceAlongTheRotatedWall()
    {
        var start = new Point(100, 100);
        var last = new Point(100, 300);
        var corner = new Point(0, 200);
        foreach (var end in new Point[] { new(12, 212), new(-12, 188) })
            Assert.True((Walls.SnapClosure(start, last, end, 1) - corner).ToVector().Length < 1e-6);
        Assert.Equal(new Point(12, 212), Walls.SnapClosure(start, last, new(12, 212), 2));
        Assert.Equal(start, Walls.SnapClosure(start, corner, new(110, 90), 1));
        Assert.Equal(last, Walls.SnapClosure(start, last, last, 1));
    }

    [Fact]
    public void RotatedWallsAndFreehandProjectionUseLocalAxes()
    {
        var corners = Walls.Rectangle(new(10, 10), new(20, 20), new(20, 30));
        Assert.Equal(new Point(15, 25), corners[2]);
        Assert.Equal(new Point(5, 15), corners[3]);
        Assert.Equal(corners[2], Walls.Square(corners[0], corners[1], new(16, 26)));
        Assert.Equal(new Point(25, 25), Walls.Square(corners[0], corners[1], new(26, 24)));
        Assert.Empty(Walls.Rectangle(default, default, new(1, 1)));
        Assert.Empty(Walls.Rectangle(default, new(1, 1), new(3, 3)));
    }
}

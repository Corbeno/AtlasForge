namespace AtlasForge.Tests;

public class OsmTests
{
    [Fact]
    public void StandaloneClassificationWorksWithoutPlugins()
    {
        var way = new Feature(new(Kind.Way, 1), 2, default, [1, 2], new() { ["highway"] = "primary_link" });
        Assert.Equal(("primary", true), Osm.Highway(way));
        Assert.Equal("line", Osm.Geometry(way));
        Assert.False(Osm.IsSharedPath(way));
        var path = way with
        {
            Tags = new Dictionary<string, string>
            {
                ["highway"] = "path",
                ["foot"] = "designated",
                ["bicycle"] = "designated",
            },
        };
        Assert.True(Osm.IsSharedPath(path));
        Assert.Equal("Path", Osm.Describe(path));
        Assert.True(
            Osm.IsWater(way with { Tags = new Dictionary<string, string> { ["natural"] = "water" } })
        );
        Assert.True(
            Osm.IsVegetated(way with { Tags = new Dictionary<string, string> { ["landuse"] = "forest" } })
        );
    }

    [Fact]
    public void JsonAndXmlAgreeOnCoordinatesAndRelationRoles()
    {
        using var json = new MemoryStream(
            """
            {"elements":[{"type":"node","id":20,"version":1,"lat":41.1,"lon":-87.2},
            {"type":"relation","id":30,"version":2,"members":[{"type":"node","ref":20,"role":"label"}]}]}
            """u8.ToArray()
        );
        var items = Osm.ReadJson(json);
        Assert.Equal(Mercator.Project(41.1, -87.2), items[0].Position);
        Assert.Equal(new Member(Key.N(20), "label"), Assert.Single(items[1].Members));
        using var xml = new MemoryStream();
        Osm.Write(xml, [.. items], false);
        xml.Position = 0;
        var roundTrip = Osm.Read(xml);
        Assert.Equal(items[1].Members[0], roundTrip[1].Members[0]);
        Assert.True((roundTrip[0].Position - items[0].Position).ToVector().Length < 0.01);
    }

    [Fact]
    public void ReorientingAWayPreservesTravelAndDoesNotMutateTheOriginal()
    {
        var way = new Feature(
            new(Kind.Way, 7),
            1,
            default,
            [4, 5],
            new()
            {
                ["oneway"] = "yes",
                ["incline"] = "8%",
                ["cycleway:left"] = "lane",
                ["lanes:forward"] = "2",
            }
        );
        var reversed = Osm.Reversed(way, preserveTravel: true);
        Assert.Equal([5L, 4L], reversed.Nodes.ToArray());
        Assert.Equal("-1", reversed.Get("oneway"));
        Assert.Equal("-8%", reversed.Get("incline"));
        Assert.Equal("lane", reversed.Get("cycleway:right"));
        Assert.Equal("2", reversed.Get("lanes:backward"));
        Assert.Equal("yes", Osm.Reversed(way, preserveTravel: false).Get("oneway"));
        Assert.Equal("lane", way.Get("cycleway:left"));
        Assert.Throws<InvalidOperationException>(() => Osm.MergeTags([way, reversed]));
    }

    [Fact]
    public void MultipolygonRolesFollowNestingRegardlessOfInputOrder()
    {
        static Point[] Box(int a, int b) => [new(a, a), new(a, b), new(b, b), new(b, a), new(a, a)];
        Assert.Equal(["inner", "outer", "outer"], Osm.MultipolygonRoles([Box(2, 8), Box(3, 7), Box(0, 10)]));
        Assert.Throws<InvalidOperationException>(() => Osm.MultipolygonRoles([Box(0, 5), Box(5, 10)]));
    }
}

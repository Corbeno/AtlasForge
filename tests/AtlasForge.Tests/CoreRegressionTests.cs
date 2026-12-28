using System.Text;
using System.Xml.Linq;

namespace AtlasForge.Tests;

public class CoreRegressionTests
{
    static List<Feature> Read(string input)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(input));
        return input.StartsWith('<') ? Osm.Read(stream) : Osm.ReadJson(stream);
    }

    static XElement Write(Feature[] items, bool diff = false)
    {
        using var stream = new MemoryStream();
        Osm.Write(stream, items, diff);
        stream.Position = 0;
        return XElement.Load(stream);
    }

    [Theory]
    [InlineData("""<osm><node id="1" lat="89" lon="12.5"/></osm>""", 89)]
    [InlineData("""{"elements":[{"type":"node","id":1,"lat":-89,"lon":12.5}]}""", -89)]
    public void PolarCoordinatesSurviveUnrelatedEditsUntilMoved(string input, int latitude)
    {
        var doc = new Document();
        doc.Merge(Read(input));
        doc.Commit([doc.Node(Mercator.Project(10, 10))]);
        var xml = Write(doc.Snapshot(false));
        Assert.Equal("AtlasForge", (string?)xml.Attribute("generator"));
        var node = xml.Elements("node").Single(n => (int)n.Attribute("id")! == 1);
        Assert.Equal(latitude, (double)node.Attribute("lat")!);
        Assert.Equal(12.5, (double)node.Attribute("lon")!);

        doc.Commit([doc.Items[Key.N(1)] with { Position = Mercator.Project(30, 45) }]);
        var moved = Write(doc.Snapshot(true), true).Element("modify")!.Element("node")!;
        Assert.Equal(30, (double)moved.Attribute("lat")!);
        Assert.Equal(45, (double)moved.Attribute("lon")!);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeleteRecordsKeepCoordinatePresence(bool diff)
    {
        var doc = new Document();
        doc.Merge(
            Read(
                """
                <osm>
                  <node id="1" action="delete"/>
                  <node id="2" action="delete" lat="0" lon="0"/>
                </osm>
                """
            )
        );
        var xml = Write(doc.Snapshot(diff), diff);
        var nodes = xml.Descendants("node").ToDictionary(n => (int)n.Attribute("id")!);
        Assert.Null(nodes[1].Attribute("lat"));
        Assert.Null(nodes[1].Attribute("lon"));
        Assert.Equal(0, (double)nodes[2].Attribute("lat")!);
        Assert.Equal(0, (double)nodes[2].Attribute("lon")!);
    }

    [Fact]
    public void JsonDistinguishesMissingHistoryCoordinatesFromZero()
    {
        var items = Read(
            """
            {"elements":[{"type":"node","id":1,"visible":false},{"type":"node","id":2,"lat":0,"lon":0}]}
            """
        );
        Assert.Equal(Mercator.Project(0, 0), items[1].Position);
        var deleted = Write([items[0]]).Element("node")!;
        Assert.Equal("false", (string?)deleted.Attribute("visible"));
        Assert.Null(deleted.Attribute("lat"));
        Assert.Null(deleted.Attribute("lon"));
    }

    [Theory]
    [InlineData("""{"elements":[{"type":"node","id":1}]}""")]
    [InlineData("""{"elements":[{"type":"node","id":1,"lat":0}]}""")]
    [InlineData("""{"elements":[{"type":"node","id":1,"lon":0}]}""")]
    public void VisibleNodesRequireBothCoordinates(string json) =>
        Assert.Throws<InvalidDataException>(() => Read(json));

    [Fact]
    public void RelationChangesRefreshSharedVerticesAcrossMergesAndHistory()
    {
        var rings = Read(
            """
            <osm>
              <node id="1" lat="0" lon="0"/>
              <node id="2" lat="1" lon="0"/>
              <node id="3" lat="1" lon="1"/>
              <node id="4" lat="-1" lon="0"/>
              <node id="5" lat="-1" lon="-1"/>
              <way id="6"><nd ref="1"/><nd ref="2"/><nd ref="3"/><nd ref="1"/></way>
              <way id="7"><nd ref="1"/><nd ref="4"/><nd ref="5"/><nd ref="1"/></way>
            </osm>
            """
        );
        var relation = new Feature(
            new(Kind.Relation, 8),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(new(Kind.Way, 6), "outer")]
        );
        var shared = Key.N(1);
        var batch = new Document();
        batch.Merge(rings.Append(relation));
        Assert.False(batch.Index.Shapes[shared].HoverOnly);

        var doc = new Document();
        doc.Merge(rings);
        Assert.True(doc.Index.Shapes[shared].HoverOnly);
        doc.Merge([relation]);
        Assert.False(doc.Index.Shapes[shared].HoverOnly);
        doc.Commit([], relation);
        Assert.True(doc.Index.Shapes[shared].HoverOnly);
        doc.History(false);
        Assert.False(doc.Index.Shapes[shared].HoverOnly);
    }

    [Fact]
    public void StraightenRejectsEmptyInputBeforeReadingEndpoints() =>
        Assert.Throws<InvalidOperationException>(() => Geometry.Straighten([]));
}

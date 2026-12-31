namespace AtlasForge.Tests;

public class NodeDisplayTests
{
    [Theory]
    [InlineData("true", nameof(NodeMode.Adaptive))]
    [InlineData("false", nameof(NodeMode.Hidden))]
    [InlineData("\"invalid\"", nameof(NodeMode.Adaptive))]
    [InlineData("null", nameof(NodeMode.Adaptive))]
    public void BooleanAndInvalidNodeSettings(string json, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{\"Nodes\":" + json + "}");
            Assert.Equal(expected, DisplayPlugin.ReadNodes(new PluginPreferences(path)).ToString());
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Theory]
    [InlineData("natural", "tree", "roentgen-tree")]
    [InlineData("leisure", "picnic_table", "maki-picnic-site")]
    [InlineData("amenity", "bench", "temaki-bench")]
    [InlineData("shop", "supermarket", "maki-grocery")]
    public void StandalonePointsKeepFallbackGeometryAndReservePinSpace(
        string tag,
        string value,
        string symbol
    )
    {
        var node = new Feature(Key.N(1), 1, default, [], new() { [tag] = value, ["name"] = "Example" });
        Shape shape = new(node, [default], default);
        var mesh = Assert.IsType<PreparedMesh>(
            NodeIcons.Build(default, [shape], s => Cartography.Default(s, default), [])
        );
        Assert.Equal(new NodeIcon(node.Key, default, symbol, 0), Assert.Single(mesh.Icons));
        Assert.Contains(
            $"AtlasForge.Icons.{symbol}.svg",
            typeof(NodeIcon).Assembly.GetManifestResourceNames()
        );
        Assert.Single(mesh.Lines);
        var label = Assert.Single(mesh.Labels);
        Assert.True(label.Background(default, new(36, 16)).Bottom < -24);
        var other = new Feature(Key.N(2), 1, default, [], new() { ["name"] = "Other" });
        var plain = Assert.IsType<PreparedMesh>(
            NodeIcons.Build(
                default,
                [new(node, [default], default, 1), new(other, [default], default)],
                s => Cartography.Default(s, default),
                []
            )
        );
        Assert.Empty(plain.Icons);
        Assert.Single(plain.Lines);
    }

    [Fact]
    public void OnlyPlacedPinsReplaceTheirOwnDots()
    {
        static Shape Node(long id, double x, string amenity)
        {
            var position = new Point(x, 10);
            var feature = new Feature(Key.N(id), 1, position, [], new() { ["amenity"] = amenity });
            return new(feature, [position], new Rect(position, default(Size)));
        }
        var mesh = NodeIcons.Build(
            default,
            [Node(1, 1, "other"), Node(2, 10, "bench"), Node(3, 11, "cafe")],
            s => Cartography.Default(s, default),
            []
        );
        Dictionary<Cell, Mesh> scene = new() { [default] = mesh };
        var camera = new Camera
        {
            Center = new(10, 10),
            Size = new(400, 300),
            Zoom = 18,
        };
        var icons = new NodeIcons(() => null);
        icons.Arrange(camera, scene, true);
        Assert.False(icons.ReplacesDot(default, 0));
        Assert.True(icons.ReplacesDot(default, 1));
        Assert.False(icons.ReplacesDot(default, 2));
        camera.Zoom = 21;
        icons.Arrange(camera, scene, true);
        Assert.True(icons.ReplacesDot(default, 1));
        Assert.True(icons.ReplacesDot(default, 2));
        icons.Arrange(camera, scene, false);
        Assert.False(icons.ReplacesDot(default, 1));
        Assert.False(icons.ReplacesDot(default, 2));
    }

    [Fact]
    public void AdaptiveDetailIncreasesAcrossEditingZooms()
    {
        IVertexDisplay display = new DisplayPlugin();
        Assert.True(display.ShowHoverHandles);
        Assert.Equal(0d, display.NodeDetail(Camera.EditingZoom));
        Assert.Equal(0.5, display.NodeDetail(17.25));
        Assert.Equal(1d, display.NodeDetail(19));
        Assert.Equal(1d, display.NodeDetail(21));
    }

    [Fact]
    public void AdaptiveSpacingCrossesBucketAndLayerBoundaries()
    {
        var batch = new AdaptiveNodes();
        var junction = new Stroke(0, 0, 0, 0, 9, 0, -1, 0);
        var tree = junction with { Dash = -2, Width = 8 };
        batch.Begin(0);
        batch.Add(junction, 7, 7);
        batch.Add(tree, 9, 9);
        batch.Add(tree, 14, 7);
        batch.Add(tree, 7, 15);
        Assert.Equal(1, batch.VertexCount);
        Assert.Equal(3, batch.Points.Count);
        Assert.Equal(-0.65f, batch.Points[0].Distance, 4);
        Assert.True(batch.Points[1].Distance < batch.Points[2].Distance);
        Assert.Equal(15, batch.Points[2].Y);
        float scale = batch.SizeScale;
        batch.Begin(0.75);
        batch.Add(tree, 9, 9);
        batch.Add(tree, 7, 7);
        Assert.Equal(2, batch.Points.Count);
        Assert.Equal(0, batch.VertexCount);
        Assert.True(batch.SizeScale > scale);
        Assert.InRange(batch.Points[0].Distance, -0.2f, 0);
        batch.Begin(1);
        batch.Add(tree, 9, 9);
        Assert.Equal(1, batch.SizeScale);
        Assert.Equal(0, Assert.Single(batch.Points).Distance);
    }
}

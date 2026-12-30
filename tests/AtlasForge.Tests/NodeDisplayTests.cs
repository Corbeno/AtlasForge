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

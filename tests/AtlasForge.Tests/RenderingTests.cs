namespace AtlasForge.Tests;

public class RenderingTests
{
    [Theory]
    [InlineData("line.vert")]
    [InlineData("line.frag")]
    [InlineData("fill.vert")]
    [InlineData("fill.frag")]
    [InlineData("imagery.vert")]
    [InlineData("imagery.frag")]
    public void EmbeddedStagesHaveBothGraphicsProfiles(string file)
    {
        string Read(string name) =>
            name == file
                ? PluginBuilder.Stage(
                    name.StartsWith("imagery", StringComparison.Ordinal)
                        ? typeof(ImageryPlugin).Assembly
                        : typeof(VectorMapPlugin).Assembly,
                    name
                )
                : ShaderCompiler.ReadEmbedded(name);
        var desktop = ShaderCompiler.Source(file, false, Read);
        var es = ShaderCompiler.Source(file, true, Read);
        Assert.StartsWith("#version 330 core", desktop);
        Assert.StartsWith("#version 300 es", es);
        Assert.Contains("precision highp float;", es);
        Assert.Contains("void main(", desktop);
        Assert.Equal(desktop.Split("#line 1").Last(), es.Split("#line 1").Last());
    }

    [Theory]
    [InlineData(true, "es.glsl")]
    [InlineData(false, "desktop.glsl")]
    public void LiveSourcesUseActiveHeaderAndResetStageLineNumbers(bool gles, string profile)
    {
        var sources = new Dictionary<string, string> { [profile] = "// header\n", ["line.frag"] = "stage" };
        Assert.Equal(
            "// header\n#line 1\nstage",
            ShaderCompiler.Source("line.frag", gles, file => sources[file])
        );
    }

    [Fact]
    public void TaggedPointsStayVisibleWhenUntaggedVerticesAreHidden()
    {
        Assert.True(RenderMetrics.IsVisibleAtZoom(StrokeLayer.TaggedPoint, 15.5, false));
        Assert.False(RenderMetrics.IsVisibleAtZoom(StrokeLayer.Vertex, 15.5, true));
        Assert.False(RenderMetrics.IsVisibleAtZoom(StrokeLayer.Vertex, 18, false));
        Assert.True(RenderMetrics.IsVisibleAtZoom(StrokeLayer.Vertex, 17.75, true));
    }

    [Fact]
    public void GpuLayoutsMatchVertexAttributes()
    {
        Assert.Equal(12, System.Runtime.InteropServices.Marshal.SizeOf<Fill>());
        Assert.Equal(32, System.Runtime.InteropServices.Marshal.SizeOf<Stroke>());
    }

    [Fact]
    public void DashDistancesContinueAroundCorners()
    {
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3], new() { ["highway"] = "path" });
        Point[] points = [new(100, 100), new(103, 104), new(103, 114)];
        var shape = new Shape(way, [.. points], Shape.Extent(points));
        var mesh = Mesh.Build(shape.Bucket, [shape], s => Cartography.Default(s, default));
        Assert.Equal(new float[] { 0, 5 }, mesh.Lines.Where(l => l.Dash > 0).Select(l => l.Distance));
        Assert.Equal(mesh.Lines.Length, mesh.Starts[^1]);
        Assert.Equal(Mesh.Layers + 1, mesh.Starts.Length);
    }

    [Fact]
    public void ConcaveAreaTriangulationPreservesArea()
    {
        var area = new Feature(
            new(Kind.Way, 1),
            1,
            default,
            [1, 2, 3, 4, 5, 6, 1],
            new() { ["building"] = "yes" }
        );
        Point[] p = [new(0, 0), new(8, 0), new(8, 3), new(3, 3), new(3, 8), new(0, 8), new(0, 0)];
        var mesh = Mesh.Build(default, [new Shape(area, [.. p], Shape.Extent(p))], s =>
            Cartography.Default(s, default)
        );
        double sum = 0;
        foreach (var triangle in mesh.Fills.Chunk(3))
        {
            var a = triangle[0];
            var b = triangle[1];
            var c = triangle[2];
            sum += Math.Abs((b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X)) / 2d;
        }
        Assert.Equal(39, sum, 5);
    }

    [Fact]
    public void PanningAndOverlappingDataDoNotMoveAnAcceptedLabel()
    {
        var camera = new Camera { Zoom = 19, Size = new(1024, 768) };
        var original = new Label(Key.N(3), camera.Center, "Main", 0);
        var duplicate = original with { Key = Key.N(1), Position = camera.Center + new Point(2, 0) };
        var mesh = new Mesh(camera.View, [], [], [], [original]);
        var layout = new LabelLayout();
        layout.Update(camera, 1, [mesh], _ => 40);
        camera.Center += new Point(10, 0);
        layout.Update(camera, 1, [mesh], _ => 40);
        Assert.Equal(1, layout.Updates);
        layout.Update(camera, 2, [mesh with { Labels = [duplicate, original] }], _ => 40);
        Assert.Equal(original, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void CoreAndRendererDoNotReferenceDesktop()
    {
        Assert.NotSame(typeof(Document).Assembly, typeof(MapRenderer).Assembly);
        Assert.DoesNotContain(typeof(Document).Assembly.GetReferencedAssemblies(), a =>
            a.Name is "AtlasForge" or "AtlasForge.Rendering" or "Silk.NET.OpenGLES"
        );
        Assert.DoesNotContain(typeof(MapRenderer).Assembly.GetReferencedAssemblies(), a =>
            a.Name == "AtlasForge"
        );
    }
}

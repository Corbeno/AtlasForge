namespace AtlasForge.Tests;

public class RenderingTests
{
    [Fact]
    public void DistantInteriorSkipsLargeEdgeSubtreesAndBoundaryHitsRemainLocal()
    {
        // Four sides of 400 segments each. Trace the same relative skip offsets as fill.frag.
        var ring = Enumerable
            .Range(0, 1600)
            .Select(i =>
                (i / 400) switch
                {
                    0 => new Point(i, 0),
                    1 => new Point(400, i - 400),
                    2 => new Point(1200 - i, 400),
                    _ => new Point(0, 1600 - i),
                }
            )
            .Append(default)
            .ToArray();
        var area = new Feature(new(Kind.Relation, 1), 1, default, []);
        var shape = new MultipartShape(area, [ring], []) { IsArea = true };
        var mesh = Mesh.Build(default, [shape], _ => default);
        var (vertices, edges) = FillBuffers.Build(default, mesh);
        Assert.NotEmpty(vertices);
        Assert.Equal(edges.Length, vertices[0].End);
        (int Boxes, int Segments) Trace(Point p, double padding)
        {
            int boxes = 0;
            int segments = 0;
            int i = 0;
            while (i < edges.Length)
            {
                var box = edges[i++];
                var node = edges[i++];
                boxes++;
                if (
                    p.X < box.X - padding
                    || p.Y < box.Y - padding
                    || p.X > box.Z + padding
                    || p.Y > box.W + padding
                )
                    i += (int)node.X;
                else
                {
                    segments += (int)node.Y;
                    i += (int)node.Y;
                }
            }
            Assert.Equal(edges.Length, i);
            return (boxes, segments);
        }

        var interior = Trace(new(200, 200), 24);
        Assert.True(interior.Boxes < 20);
        Assert.Equal(0, interior.Segments);
        Assert.InRange(Trace(new(200, 23), 24).Segments, 1, 80);
        Assert.Equal(1600, Trace(default, 500).Segments);
    }

    [Fact]
    public void LayoutLetsPluginsChooseWhichTextToMeasure()
    {
        var camera = new Camera { Zoom = 12, Size = new(800, 600) };
        var label = new Label(Key.N(1), camera.Center, new string('x', 80), 10);
        var other = label with { Key = Key.N(2), Text = "skip" };
        var mesh = new Mesh(camera.View, [], [], [], [label, other]);
        var layout = new LabelLayout((candidate, zoom) => zoom == 12 && candidate.Key == label.Key);
        layout.Update(camera, 1, [mesh], text =>
        {
            Assert.Equal(label.Text, text);
            return new(120, 16);
        });
        Assert.Equal(label, Assert.Single(layout.Accepted));
        Assert.False(LabelCache.Eligible(label, camera.Zoom));
    }

    [Fact]
    public void AreaBuffersKeepCasingsAndIndependentEdgeRanges()
    {
        var data = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3, 1]);
        var shape = new Shape(data, [new(0, 0), new(8, 0), new(8, 8), new(0, 0)], new(0, 0, 8, 8))
        {
            IsArea = true,
        };
        var mesh = Mesh.Build(default, [shape, shape with { AreaPriority = 1 }], _ => new FeatureStyle(
            new PenStyle(1, 2, 3, 4),
            5,
            0,
            0,
            null,
            0
        ));
        var (vertices, edges) = FillBuffers.Build(default, mesh);
        Assert.Equal(12, mesh.AreaOutlines.Length);
        Assert.Equal(6, vertices.Length);
        Assert.Equal(6, edges.Length);
        Assert.Equal(3, vertices[2].End);
        Assert.Equal(3, vertices[3].Start);
        Assert.Equal(6, vertices[5].End);
    }

    [Fact]
    public void EdgeBlocksSpanContoursWithoutAddingConnectingSegments()
    {
        var area = new Feature(new(Kind.Relation, 1), 1, default, []);
        Point[] Row(int y) => Enumerable.Range(0, 11).Select(x => new Point(x, y)).ToArray();
        var shape = new MultipartShape(area, [], [Row(0), Row(50)]) { IsArea = true };
        var mesh = Mesh.Build(default, [shape], s => Cartography.Default(s, default));
        var (vertices, edges) = FillBuffers.Build(default, mesh);

        // One root and two leaves. The first leaf spans both rows.
        Assert.NotEmpty(vertices);
        Assert.Equal(26, edges.Length);
        Assert.Equal(new System.Numerics.Vector4(0, 0, 10, 50), edges[2]);
        Assert.Equal(new System.Numerics.Vector4(6, 50, 10, 50), edges[20]);
        Assert.All(edges.Skip(4).Take(16).Concat(edges.Skip(22)), edge => Assert.Equal(edge.Y, edge.W));
    }

    [Fact]
    public void RelationMeshAndPickingRespectHolesAndIslands()
    {
        var building = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", ["building"] = "yes" }
        );
        Point[] Square(int a, int b) => [new(a, a), new(b, a), new(b, b), new(a, b), new(a, a)];
        var outline = new MultipartShape(building, [Square(0, 300), Square(60, 240), Square(120, 180)], [])
        {
            IsArea = true,
        };
        var doc = new Document();
        doc.SetFeatureRules(null, null, Cartography.Priority, _ => outline);
        doc.Merge([building]);
        bool Hit(int x) => doc.Index.Pick(new(x, 150), 2, areaInset: 24)?.Data.Key == building.Key;
        Assert.True(Hit(20));
        Assert.False(Hit(30));
        Assert.True(Hit(45));
        Assert.False(Hit(75));
        Assert.False(Hit(105));
        Assert.True(Hit(135));
        var cell = outline.Bucket;
        var mesh = Mesh.Build(cell, doc.Index.CellShapes(cell), s => Cartography.Default(s, default));
        Assert.Equal(100, Assert.Single(mesh.AreaLayers).Priority);
        var (vertices, edges) = FillBuffers.Build(default, mesh);
        Assert.Equal(12, edges.Length);
        Assert.All(edges, edge => Assert.True(edge.X == edge.Z || edge.Y == edge.W));
        Assert.All(vertices, v => Assert.Equal(12f, v.End));
        var area = mesh
            .Fills.Chunk(3)
            .Sum(t =>
                Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (t[2].X - t[0].X)) / 2
            );
        Assert.Equal(300 * 300 - 180 * 180 + 60 * 60, area);
    }

    [Fact]
    public void CustomPatternBatchesAndStylesWaysAndRelations()
    {
        var stripes = new FillPattern(8, 8, (x, y) =>
            x < 2 ? Avalonia.Media.Color.FromArgb(128, 255, 0, 0) : default
        );
        Assert.Equal(new byte[] { 128, 0, 0, 128 }, stripes.Pixels[..4].ToArray());
        Assert.Equal(new byte[4], stripes.Pixels.Slice(16, 4).ToArray());
        var park = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3, 1], new() { ["leisure"] = "park" });
        Point[] points = [new(0, 0), new(10, 0), new(10, 10), new(0, 0)];
        var shape = new Shape(park, [.. points], new Rect(0, 0, 10, 10));
        var plain = shape with { Data = park with { Tags = new Dictionary<string, string>() } };
        FeatureStyle Style(Shape s) =>
            Cartography.Default(s, default) with
            {
                Pattern = s.IsArea && s.Data.Get("leisure") == "park" ? stripes : null,
            };
        var mesh = Mesh.Build(default, [plain, shape, shape, plain], Style);
        Assert.Equal([3, 9, 12], mesh.AreaLayers.Select(l => l.FillEnd));
        Assert.Null(mesh.AreaLayers[0].Pattern);
        Assert.Same(stripes, mesh.AreaLayers[1].Pattern);
        Assert.Null(mesh.AreaLayers[2].Pattern);
        var relation = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", ["leisure"] = "park" }
        );
        var outline = new MultipartShape(relation, [points], []) { IsArea = true };
        var multi = Mesh.Build(default, [outline], Style);
        Assert.Same(stripes, Assert.Single(multi.AreaLayers).Pattern);
    }

    [Fact]
    public void AreaPatternsUseDistinctArtworkAndRespectTagPrecedence()
    {
        FillPattern Pattern(string key, string value, string? detail = null, string? variant = null)
        {
            var tags = new Dictionary<string, string> { [key] = value };
            if (detail != null)
                tags[detail] = variant!;
            var area = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3, 1], tags);
            return Assert.IsType<FillPattern>(MapPatterns.For(area));
        }

        var tiles = new List<FillPattern>();
        foreach (
            var use in new[]
            {
                "cemetery",
                "construction",
                "farmland",
                "farmyard",
                "flowerbed",
                "forest",
                "grass",
                "landfill",
                "orchard",
                "quarry",
                "vineyard",
            }
        )
            tiles.Add(Pattern("landuse", use));
        foreach (var natural in new[] { "beach", "scrub", "water", "wetland" })
            tiles.Add(Pattern("natural", natural));
        foreach (var religion in new[] { "christian", "buddhist", "muslim", "jewish" })
            tiles.Add(Pattern("landuse", "cemetery", "religion", religion));
        foreach (var leaf in new[] { "leafless", "broadleaved", "needleleaved" })
        {
            var wood = Pattern("natural", "wood", "leaf_type", leaf);
            Assert.Same(wood, Pattern("landuse", "forest", "leaf_type", leaf));
            tiles.Add(wood);
        }
        foreach (var type in new[] { "marsh", "swamp", "bog", "reedbed" })
            tiles.Add(Pattern("natural", "wetland", "wetland", type));
        tiles.Add(Pattern("natural", "water", "water", "pond"));
        tiles.Add(Pattern("natural", "water", "water", "reservoir"));
        Assert.Equal(28, tiles.Select(t => Convert.ToBase64String(t.Pixels)).Distinct().Count());
        Assert.All(tiles, t => Assert.True(t.Pixels.ContainsAnyExcept((byte)0)));

        Assert.Same(Pattern("natural", "water", "water", "reservoir"), Pattern("amenity", "fountain"));
        Assert.Same(Pattern("landuse", "cemetery"), Pattern("amenity", "grave_yard"));
        Assert.Same(Pattern("landuse", "farmyard"), Pattern("leisure", "horse_riding"));
        Assert.Same(Pattern("landuse", "construction"), Pattern("landuse", "military"));
        Assert.Same(Pattern("natural", "scrub"), Pattern("golf", "rough", "surface", "grass"));
        Assert.Same(Pattern("natural", "beach"), Pattern("surface", "sand"));
        Assert.Same(Pattern("landuse", "grass"), Pattern("golf", "fairway"));
        Assert.Same(Pattern("landuse", "meadow"), Pattern("golf", "green"));
        Assert.NotEqual(Pattern("landuse", "grass").ImageryFill, Pattern("landuse", "meadow").ImageryFill);
        Assert.Same(Pattern("landuse", "orchard"), Pattern("landuse", "orchard", "surface", "grass"));
    }

    [Theory]
    [InlineData("building")]
    [InlineData("building:part")]
    public void AreaPatternsSkipStructuresAndLinearFeatures(string key)
    {
        var area = new Feature(
            new(Kind.Way, 1),
            1,
            default,
            [1, 2, 3, 1],
            new() { [key] = "yes", ["surface"] = "grass" }
        );
        Assert.Null(MapPatterns.For(area));
        var line = new Feature(new(Kind.Way, 2), 1, default, [1, 2], new() { ["surface"] = "grass" });
        Assert.Null(Cartography.Default(new Shape(line, [new(0, 0), new(10, 0)], default), default).Pattern);
    }

    [Theory]
    [InlineData("natural", "wood")]
    [InlineData("landuse", "forest")]
    public void WoodlandMultipolygonsUseGreenEdges(string key, string value)
    {
        var forest = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", [key] = value }
        );
        Assert.Equal(StrokeStyles.GreenArea, Cartography.For(forest, true));
        Assert.True(Osm.IsWoodland(forest));
        Assert.False(
            Osm.IsWoodland(forest with { Tags = new Dictionary<string, string> { ["natural"] = "scrub" } })
        );
        var way = forest with { Key = new(Kind.Way, 1), Nodes = [1, 2, 3, 1] };
        var shape = new Shape(way, [new(0, 0), new(10, 0), new(10, 10), new(0, 0)], new Rect(0, 0, 10, 10));
        var mesh = Mesh.Build(default, [shape], s => Cartography.Default(s, default));
        Assert.Same(MapPatterns.Trees, Assert.Single(mesh.AreaLayers).Pattern);
    }

    [Theory]
    [InlineData(0, true, StrokeLayer.Outline)]
    [InlineData(6, false, StrokeLayer.Road)]
    [InlineData(6, true, StrokeLayer.Arterial)]
    public void MeshPacksStrokesAndPointPatternsInLayerOrder(float outer, bool arterial, StrokeLayer layer)
    {
        var doc = new Document();
        var vertex = doc.Node(new(10, 20));
        var tagged = doc.Node(new(30, 40)) with
        {
            Tags = new Dictionary<string, string> { ["natural"] = "tree" },
        };
        var way = doc.Way([vertex.Key.Id, tagged.Key.Id], false);
        var line = new Shape(way, [vertex.Position, tagged.Position], new Rect(10, 20, 20, 20));
        var mesh = Mesh.Build(
            default,
            [
                new Shape(tagged, [tagged.Position], default),
                line,
                new Shape(vertex, [vertex.Position], default),
            ],
            _ => new FeatureStyle { Stroke = new(0, 3, Outer: outer, Arterial: arterial), Size = 8 }
        );

        Stroke SingleStroke(StrokeLayer group)
        {
            int i = (int)group;
            return Assert.Single(mesh.Lines[mesh.Starts[i]..mesh.Starts[i + 1]]);
        }
        Assert.Equal(outer == 0 ? 3 : 4, mesh.Lines.Length);
        if (outer > 0)
            Assert.Equal(outer, SingleStroke(StrokeLayer.Casing).Width);
        Assert.Equal(3, SingleStroke(layer).Width);
        Assert.Equal(-1, SingleStroke(StrokeLayer.Vertex).Dash);
        Assert.Equal(-2, SingleStroke(StrokeLayer.TaggedPoint).Dash);
    }

    [Theory]
    [InlineData(15.5, 24)]
    [InlineData(19, 24)]
    [InlineData(20.5, 39)]
    [InlineData(23, 64)]
    public void AreaBandMatchesPickingAcrossZoomLevels(double zoom, double width)
    {
        var camera = new Camera { Zoom = zoom };
        var doc = new Document();
        var a = doc.Node(new(0, 0));
        var b = doc.Node(new(200, 0));
        var c = doc.Node(new(0, 200));
        var ring = doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], true);
        doc.Commit([a, b, c, ring]);
        var inset = VectorMetrics.AreaInset(zoom) / camera.Scale;
        Shape? Pick(double pixels) =>
            doc.Index.Pick(new(50, pixels / camera.Scale), 8 / camera.Scale, areaInset: inset);
        Assert.Equal(ring.Key, Pick(width - 1)?.Data.Key);
        Assert.Null(Pick(width + 1));
    }

    [Fact]
    public void MeshKeepsStandalonePointsAndJunctionsAcrossEdits()
    {
        var doc = new Document();
        var nodes = Enumerable
            .Range(1, 7)
            .Select(i => new Feature(Key.N(i), 1, new(i, 10), [], null))
            .ToArray();
        nodes[6] = nodes[6] with { Tags = new Dictionary<string, string> { ["natural"] = "tree" } };
        doc.Merge(nodes);
        var way = doc.Way([1, 2, 3, 4, 2, 5], false);
        doc.Commit([way]);
        float[] Markers() =>
            Mesh.Build(
                    default,
                    doc.Index.Shapes.Values.Where(s => s.Data.Key.Type == Kind.Node).ToArray(),
                    s => Cartography.Default(s, default)
                )
                .Lines.Select(line => line.X)
                .Order()
                .ToArray();

        Assert.Equal(new float[] { 2, 6, 7 }, Markers());
        Assert.True(doc.Index.Shapes[Key.N(2)].Shared);
        doc.Commit([doc.Way([3, 6], false)]);
        Assert.Equal(new float[] { 2, 3, 7 }, Markers());
        doc.History(false);
        Assert.Equal(new float[] { 2, 6, 7 }, Markers());
        doc.History(false);
        Assert.Equal(7, Markers().Length);
    }

    [Fact]
    public void AdjoiningAreasHideSharedCornersUntilALineUsesThem()
    {
        var doc = new Document();
        var a = doc.Node(new(10, 10));
        var b = doc.Node(new(50, 10));
        var c = doc.Node(new(10, 50));
        var d = doc.Node(new(50, 50));
        var grass = doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], true);
        var building = doc.Way([b.Key.Id, d.Key.Id, c.Key.Id, b.Key.Id], true);
        doc.Commit([a, b, c, d, grass, building]);
        Stroke[] Markers() =>
            Mesh.Build(default, [doc.Index.Shapes[b.Key], doc.Index.Shapes[c.Key]], s =>
                Cartography.Default(s, default)
            ).Lines;

        Assert.True(doc.Index.Shapes[b.Key].Shared);
        Assert.Empty(Markers());
        doc.Commit([doc.Way([a.Key.Id, b.Key.Id], false)]);
        Assert.Single(Markers());
        doc.History(false);
        Assert.Empty(Markers());
        doc.Commit([building with { Tags = new Dictionary<string, string> { ["area"] = "no" } }]);
        Assert.Equal(2, Markers().Length);
        doc.History(false);
        Assert.Empty(Markers());
        doc.SetFeatureRules(f => f.Key == grass.Key ? false : null, null);
        Assert.Equal(2, Markers().Length);
    }

    [Fact]
    public void BuildingBandWinsOverSmallerLandUseAndItsEdge()
    {
        var doc = new Document();
        var registry = new PluginRegistry();
        registry.Start(BundledPlugins.Create().Where(p => p.Id == "vector-map").ToList(), Path.GetTempPath());
        registry.BindRules(doc);
        Feature Square(int start, int end, string tag, string value)
        {
            var nodes = new[] { new Point(start, start), new(end, start), new(end, end), new(start, end) }
                .Select(p => doc.Node(p))
                .ToArray();
            var way = doc.Way([.. nodes.Select(n => n.Key.Id), nodes[0].Key.Id], true) with
            {
                Tags = new Dictionary<string, string> { [tag] = value },
            };
            doc.Commit([.. nodes, way]);
            return way;
        }
        var grass = Square(15, 80, "landuse", "grass");
        var building = Square(0, 100, "building", "warehouse");
        var mesh = Mesh.Build(default, [doc.Index.Shapes[building.Key], doc.Index.Shapes[grass.Key]], s =>
            Cartography.Default(s, default)
        );
        Assert.Equal([grass.Key, building.Key], mesh.FillRings.Select(r => r.Area.Data.Key));
        Assert.Equal(8, mesh.AreaOutlines.Length);
        Assert.Equal([0, 100], mesh.AreaLayers.Select(layer => layer.Priority));
        Key? Pick(double x) => doc.Index.Pick(new(x, 50), 2, areaInset: 24)?.Data.Key;
        Assert.Equal(building.Key, Pick(15));
        Assert.Equal(building.Key, Pick(21));
        Assert.Equal(grass.Key, Pick(30));
        Assert.Equal(grass.Key, doc.Index.Pick(new(15, 50), 2)?.Data.Key);

        // Turn the same grass into a relation. Its bare member must not win as a line.
        var relation = new Feature(
            new(Kind.Relation, 17),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", ["landuse"] = "grass" },
            [new(grass.Key, "outer")]
        );
        doc.Commit([grass with { Tags = new Dictionary<string, string>() }, relation]);
        Assert.Equal(building.Key, Pick(15));
        Assert.Equal(building.Key, Pick(21));
        Assert.Equal(relation.Key, Pick(30));
        Assert.Equal(grass.Key, doc.Index.Pick(new(15, 50), 2, waysOnly: true, areaInset: 24)?.Data.Key);
        var cell = doc.Index.RelationShapes[relation.Key].Bucket;
        var combined = Mesh.Build(cell, doc.Index.CellShapes(cell), registry.StyleResolver());
        Assert.Equal([relation.Key, building.Key], combined.FillRings.Select(r => r.Area.Data.Key));
        Assert.Equal([0, 100], combined.AreaLayers.Select(l => l.Priority));
        var prepared = new PreparedMesh(cell, combined);
        Assert.Equal(combined.Fills.Length, prepared.Buffers!.Value.Vertices.Length);
        Assert.Null((prepared with { Fills = [] }).Buffers);
    }

    [Fact]
    public void AreaPickingIsLimitedToTheInnerBandAndPrefersNodes()
    {
        var doc = new Document();
        var a = doc.Node(new(10, 10));
        var b = doc.Node(new(50, 10));
        var c = doc.Node(new(10, 50));
        var ring = doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], true);
        doc.Commit([a, b, c, ring]);
        Assert.Equal(1, doc.Index.Shapes[a.Key].WayUses);
        Assert.Null(doc.Index.Pick(new(20, 20), 1));
        Assert.Null(doc.Index.Pick(new(20, 20), 1, areaInset: 9));
        Assert.Null(doc.Index.Pick(new(20, 5), 1, areaInset: 10));
        Assert.Equal(ring.Key, doc.Index.Pick(new(22, 22), 1, areaInset: 24)?.Data.Key);
        Assert.Equal(ring.Key, doc.Index.Pick(new(20, 20), 1, areaInset: 10)?.Data.Key);
        Assert.Null(doc.Index.Pick(new(45, 45), 1, areaInset: 10));
        Assert.Equal(a.Key, doc.Index.Pick(a.Position, 1, areaInset: 10)?.Data.Key);
    }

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
        Assert.True(VectorMetrics.IsVisibleAtZoom(StrokeLayer.TaggedPoint, 15.5, false));
        Assert.True(VectorMetrics.IsVisibleAtZoom(StrokeLayer.Vertex, 15.5, true));
        Assert.False(VectorMetrics.IsVisibleAtZoom(StrokeLayer.Vertex, 18, false));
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
    public void NodeNameClearsTheStyledMarkerAndOtherLabelsRespectItsLocation()
    {
        var camera = new Camera
        {
            Zoom = 19.5,
            Size = new(1024, 768),
            Center = new(100, 100),
        };
        var doc = new Document();
        var node = doc.Node(camera.Center) with
        {
            Tags = new Dictionary<string, string> { ["name"] = "Cafe" },
        };
        doc.Commit([node]);
        var mesh = Mesh.Build(default, [doc.Index.Shapes[node.Key]], s =>
            Cartography.Default(s, default) with
            {
                Size = 24,
            }
        );
        var name = Assert.Single(mesh.Labels);
        var text = new Size(80, 32);
        var anchor = camera.Screen(node.Position);
        var box = name.Background(anchor, text);
        Assert.Equal(anchor.X, box.Center.X);
        Assert.Equal(anchor.Y - Assert.Single(mesh.Lines).Width / 2 - 4, box.Bottom);

        var road = new Label(new(Kind.Way, 1), camera.Center, "Main", 0);
        Assert.Equal(anchor, road.Background(anchor, text).Center);
        var neighbor = road with
        {
            Key = new(Kind.Way, 2),
            Position = camera.World(box.Center),
            Priority = 3,
        };
        var layout = new LabelLayout();
        layout.Update(camera, 1, [mesh with { Labels = [road, name, neighbor] }], _ => text);
        Assert.Equal(name, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void CustomStyleCanPlaceAMarkerOnALineWithoutVectorMap()
    {
        var doc = new Document();
        var a = doc.Node(new(10, 10));
        var b = doc.Node(new(40, 10));
        var line = doc.Way([a.Key.Id, b.Key.Id], false);
        doc.Commit([a, b, line]);
        var mesh = Mesh.Build(default, [doc.Index.Shapes[line.Key]], _ => new FeatureStyle
        {
            Label = "Review",
            Marker = LabelMarker.Overlay,
            Size = 16,
            LabelGap = 7,
        });
        var label = Assert.Single(mesh.Labels);
        Assert.Equal(LabelMarker.Overlay, label.Marker);
        Assert.Equal(8, label.MarkerRadius);
        Assert.Equal(85, label.Background(new(50, 100), new(40, 12)).Bottom);
    }

    [Fact]
    public void AreaMarkerCannotCoverANamedNodeAtTheSameAnchor()
    {
        var camera = new Camera
        {
            Zoom = 18,
            Size = new(800, 600),
            Center = new(100, 100),
        };
        var doc = new Document();
        var a = doc.Node(new(0, 0));
        var b = doc.Node(new(200, 0));
        var c = doc.Node(new(100, 200));
        var area = doc.Way([a.Key.Id, b.Key.Id, c.Key.Id, a.Key.Id], true) with
        {
            Tags = new Dictionary<string, string> { ["area"] = "yes", ["name"] = "Apartments" },
        };
        doc.Commit([a, b, c, area]);
        var mesh = Mesh.Build(default, [doc.Index.Shapes[area.Key]], s => Cartography.Default(s, default));
        var label = Assert.Single(mesh.Labels);
        var anchor = camera.Screen(label.Position);
        Assert.True(label.MarkerRadius > 0);
        Assert.True(label.Background(anchor, new(80, 14)).Bottom < anchor.Y - label.MarkerRadius);
        var layout = new LabelLayout();
        layout.Update(camera, 1, [mesh], _ => new(80, 14));
        Assert.Equal(label, Assert.Single(layout.Accepted));
        var node = new Label(Key.N(100), label.Position, "Cafe", 2)
        {
            Marker = LabelMarker.Existing,
            MarkerRadius = 4,
            Gap = 4,
        };
        layout.Update(camera, 2, [mesh with { Labels = [label, node] }], _ => new(80, 14));
        Assert.Equal(node, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void HiddenNamesStillReserveLargePointMarkersAcrossGridEdges()
    {
        var camera = new Camera
        {
            Zoom = 16,
            Size = new(800, 600),
            Center = new(512, 512),
        };
        var road = new Label(new(Kind.Way, 1), new(544, 512), "Main", 0);
        var point = new Label(Key.N(2), new(495, 512), "Hidden", 5)
        {
            Marker = LabelMarker.Existing,
            MarkerRadius = 40,
        };
        var mesh = new Mesh(camera.View, [], [], [], [road, point]);
        var layout = new LabelLayout(LabelCache.Eligible);
        layout.Update(camera, 1, [mesh], _ => new(10, 12));
        Assert.Empty(layout.Accepted);
        layout.Update(camera, 2, [mesh with { Labels = [road, point with { MarkerRadius = 38 }] }], _ =>
            new(10, 12)
        );
        Assert.Equal(road, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void LabelPlacementChecksOlderNeighborsAndDropsStaleReservations()
    {
        var camera = new Camera
        {
            Zoom = 16,
            Size = new(800, 600),
            Center = new(256, 256),
        };
        var first = new Label(Key.N(1), new(100, 256), "Main", 0);
        var second = new Label(Key.N(2), new(220, 256), "Oak", 0);
        var repeat = new Label(Key.N(3), new(340, 256), "Main", 0);
        var mesh = new Mesh(camera.View, [], [], [], [first, second, repeat]);
        var layout = new LabelLayout();
        layout.Update(camera, 1, [mesh], _ => new(40, 14));
        Assert.Equal([first, second], layout.Accepted);
        layout.Update(camera, 2, [mesh with { Labels = [repeat] }], _ => new(40, 14));
        Assert.Equal(repeat, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void PanningAndOverlappingDataDoNotMoveAnAcceptedLabel()
    {
        var camera = new Camera { Zoom = 19, Size = new(1024, 768) };
        var original = new Label(Key.N(3), camera.Center, "Main", 0);
        var duplicate = original with { Key = Key.N(1), Position = camera.Center + new Point(2, 0) };
        var mesh = new Mesh(camera.View, [], [], [], [original]);
        var layout = new LabelLayout();
        layout.Update(camera, 1, [mesh], _ => new(40, 14));
        camera.Center += new Point(10, 0);
        layout.Update(camera, 1, [mesh], _ => new(40, 14));
        Assert.Equal(1, layout.Updates);
        layout.Update(camera, 2, [mesh with { Labels = [duplicate, original] }], _ => new(40, 14));
        Assert.Equal(original, Assert.Single(layout.Accepted));
    }

    [Fact]
    public void CoreAndRendererDoNotReferenceDesktop()
    {
        Assert.NotSame(typeof(Document).Assembly, typeof(MapRenderer).Assembly);
        Assert.DoesNotContain(typeof(Document).Assembly.GetReferencedAssemblies(), a =>
            a.Name is "AtlasForge" or "AtlasForge.PluginApi" or "AtlasForge.Rendering" or "Silk.NET.OpenGLES"
        );
        Assert.DoesNotContain(typeof(MapRenderer).Assembly.GetReferencedAssemblies(), a =>
            a.Name is "AtlasForge" or "AtlasForge.PluginApi"
        );
    }
}

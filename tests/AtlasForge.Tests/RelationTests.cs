namespace AtlasForge.Tests;

public class RelationTests
{
    [Fact]
    public void RelationInspectorAndBrowseCommandWorkWithoutGeometryEditing()
    {
        var entries = BundledPlugins.Create();
        foreach (var entry in entries)
            entry.Enabled = entry.Id == "relations";
        var registry = new PluginRegistry();
        registry.Start(entries, Path.GetTempPath());
        Assert.True(registry.HasCommand("relations.membership"));
        Assert.Contains(registry.Resolve(p => p.Overlays), item => item.Id == "relations.preview");
    }

    [Fact]
    public void MemberFitUsesTheUnobstructedViewportAndKeepsDistantPartsVisible()
    {
        var camera = new Camera { Size = new Size(1200, 800) };
        var viewport = new Rect(0, 0, 800, 800);
        Point[] points = [new(100, 100), new(200, 200)];
        Assert.True(camera.Fit(points, viewport, Camera.EditingZoom, MapDefaults.MaxFitZoom, 0.75));
        Assert.True((camera.Screen(new(150, 150)) - viewport.Center).ToVector().Length < 0.001);
        Point[] distant = [new(1000, 1000), new(20000, 20000)];
        Assert.True(camera.Fit(distant, viewport, Camera.EditingZoom, MapDefaults.MaxFitZoom, 0.75));
        Assert.Contains(distant, p => viewport.Contains(camera.Screen(p)));
        var center = camera.Center;
        Assert.False(camera.Fit([], viewport, Camera.EditingZoom, MapDefaults.MaxFitZoom, 0.75));
        Assert.Equal(center, camera.Center);
    }

    [Fact]
    public void RepeatedVisitsAndRelationMembershipDoNotMakeAJunction()
    {
        var doc = new Document();
        var vertex = Key.N(2);
        doc.Merge([
            new(Key.N(1), 1, new(10, 10), []),
            new(vertex, 1, new(20, 20), []),
            new(Key.N(3), 1, new(30, 10), []),
            new(Key.N(4), 1, new(10, 30), []),
            new(Key.N(5), 1, new(25, 25), []),
            new(A, 1, default, [1, 2, 3, 4, 2, 5]),
            new(Group, 1, default, [], new() { ["type"] = "route" }, [new(vertex, "stop")]),
        ]);
        Assert.True(doc.Index.Shapes[vertex].Shared);
        Assert.False(doc.IsJunction(vertex));
        Assert.False(new MenuSelection(doc, [vertex]).HasJunction);
        doc.Commit([new(B, 1, default, [1, 2])]);
        Assert.True(doc.IsJunction(vertex));
        Assert.True(new MenuSelection(doc, [vertex]).HasJunction);
        doc.History(false);
        Assert.False(doc.IsJunction(vertex));
    }

    [Fact]
    public void RouteGeometryTracksMembershipVisibilityAndMovedNodes()
    {
        var doc = Areas();
        var layer = new RelationLayer();
        layer.Attach(doc);
        var view = new Rect(0, 0, 150, 150);
        var relation = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "route" },
            [new(A, ""), new(B, "")]
        );
        doc.Merge([relation]);
        Assert.Equal(A, Assert.Single(layer.Routes(view)).Data.Key);
        using (doc.Index.HideShapes([A]))
            Assert.Empty(layer.Routes(view));
        var version = layer.Revision;
        doc.Commit([doc.Items[Key.N(1)] with { Position = new(15, 15) }]);
        Assert.True(layer.Revision > version);
        Assert.Equal(new Point(15, 15), Assert.Single(layer.Routes(view)).Points[0]);
        doc.Commit([relation with { Members = [new(B, "")] }]);
        Assert.Empty(layer.Routes(view));
        doc.History(false);
        Assert.Single(layer.Routes(view));
        layer.Attach(null);
        Assert.Empty(layer.Routes(view));
    }

    [Fact]
    public void PartialWayJoinsItsNeighborWithoutBridgingTheMissingNode()
    {
        var doc = new Document();
        var relation = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(A, "outer"), new(B, "outer")]
        );
        doc.Merge([
            .. Areas().Items.Values.Where(f => f.Key.Type == Kind.Node),
            new(A, 1, default, [1, 2, 7, 4, 5]),
            new(B, 1, default, [3, 2]),
            relation,
        ]);

        Assert.Empty(Osm.RelationRings(doc, relation));
        var preview = Osm.LoadedRelationGeometry(doc, relation);
        Assert.Empty(preview.Rings);
        Assert.Equal(2, preview.Paths.Length);
        Point Node(int id) => doc.Items[Key.N(id)].Position;
        Assert.Equal([Node(1), Node(2), Node(3)], Assert.Single(preview.Paths, p => p.Length == 3));
        Assert.Equal([Node(4), Node(5)], Assert.Single(preview.Paths, p => p.Length == 2));

        // The earlier run must not escape if a later member invalidates the relation.
        var invalid = relation with { Members = relation.Members.Add(new(A, "inner")) };
        Assert.Empty(Osm.LoadedRelationGeometry(doc, invalid).Paths);
    }

    static readonly Key A = new(Kind.Way, 1);
    static readonly Key B = new(Kind.Way, 2);
    static readonly Key Group = new(Kind.Relation, 1);

    static Document Areas()
    {
        var doc = new Document();
        doc.Merge([
            new(Key.N(1), 1, new(10, 10), []),
            new(Key.N(2), 1, new(100, 10), []),
            new(Key.N(3), 1, new(10, 100), []),
            new(Key.N(4), 1, new(200, 10), []),
            new(Key.N(5), 1, new(300, 10), []),
            new(Key.N(6), 1, new(200, 100), []),
            new(A, 1, default, [1, 2, 3, 1], new() { ["building"] = "yes" }),
            new(B, 1, default, [4, 5, 6, 4], new() { ["name"] = "Library" }),
        ]);
        return doc;
    }

    [Fact]
    public void RibbonsAreOneSidedFromTheFirstSegmentThroughClosure()
    {
        var doc = new Document();
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        bool Pick(Point p) => doc.Index.Pick(p, 1, areaInset: 24)?.Data.Key == Group;
        var forest = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", ["natural"] = "wood" },
            [new(A, "outer"), new(B, "outer")]
        );
        doc.Merge([forest, new(A, 1, default, [1, 2, 3, 4, 5]), new(Key.N(1), 1, new(0, 0), [])]);
        Assert.Empty(doc.Index.RelationShapes);
        doc.Index.TakeDirty();
        doc.Merge([new(Key.N(2), 1, new(100, 0), [])]);
        Assert.Contains(default(Cell), doc.Index.Dirty);
        var segment = Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]);
        Assert.False(Pick(new(50, -9)));
        Assert.True(Pick(new(50, 9)));
        Assert.True(Pick(new(50, 20)));
        Assert.False(Pick(new(50, 25)));
        var mesh = Mesh.Build(default, [segment], s => Cartography.Default(s, default));
        Assert.Same(MapPatterns.Trees, Assert.Single(mesh.AreaLayers).Pattern);
        var (vertices, edges) = FillBuffers.Build(default, mesh);
        Assert.Single(edges);
        Assert.NotEmpty(vertices);
        Assert.All(vertices, v => Assert.Equal(1f, v.OpenPath));
        doc.Merge([new(Key.N(4), 1, new(100, 100), []), new(Key.N(5), 1, new(0, 100), [])]);
        Assert.Equal(2, Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]).Paths.Length);
        Assert.False(Pick(new(100, 45)));
        doc.Merge([new(Key.N(3), 1, new(100, 50), [])]);
        Assert.True(Pick(new(100, 45)));
        Assert.False(Pick(new(0, 50)));
        doc.Merge([new(B, 1, default, [1, 5])]);
        var closed = Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]);
        Assert.Empty(closed.Paths);
        Assert.Single(closed.Rings);
        Assert.False(Pick(new(50, -9)));
        Assert.True(Pick(new(50, 20)));
    }

    [Theory]
    [InlineData("inner", true)]
    [InlineData("outer", false)]
    public void SharpRibbonJoinUsesBothEdges(string role, bool outside)
    {
        var doc = new Document();
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        doc.Merge([
            new(Key.N(1), 1, new(0, -180), []),
            new(Key.N(2), 1, new(0, 0), []),
            new(Key.N(3), 1, new(30, -45), []),
            new(A, 1, default, [1, 2, 3]),
            new(Group, 1, default, [], new() { ["type"] = "multipolygon" }, [new(A, role), new(B, role)]),
        ]);
        bool Pick(Point p) => doc.Index.Pick(p, 1, areaInset: 24)?.Data.Key == Group;
        Assert.Equal(outside, Pick(new(10, 15)));
        Assert.Equal(outside, Pick(new(-10, 15)));
        Assert.Equal(!outside, Pick(new(10, -30)));
        Assert.False(Pick(new(10, 25)));
    }

    [Theory]
    [InlineData("outer", true)]
    [InlineData("inner", false)]
    public void PartialBandsJoinReversedWaysAndRespectTheirRole(string role, bool inside)
    {
        var doc = new Document();
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        var missing = new Key(Kind.Way, 3);
        doc.Merge([
            new(Key.N(1), 1, new(0, 0), []),
            new(Key.N(2), 1, new(100, 0), []),
            new(Key.N(3), 1, new(100, 100), []),
            new(A, 1, default, [2, 1]),
            new(B, 1, default, [2, 3]),
            new(
                Group,
                1,
                default,
                [],
                new() { ["type"] = "multipolygon", ["natural"] = "wood" },
                [new(A, role), new(B, role), new(missing, "outer")]
            ),
        ]);
        Assert.Single(Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]).Paths);
        bool Pick(Point p) => doc.Index.Pick(p, 1, areaInset: 24)?.Data.Key == Group;
        Assert.Equal(inside, Pick(new(50, 20)));
        Assert.Equal(!inside, Pick(new(50, -20)));
        Assert.Equal(inside, Pick(new(80, 50)));
        Assert.Equal(!inside, Pick(new(120, 50)));
        Assert.False(Pick(new(50, 50)));
    }

    [Fact]
    public void SeparateAreasKeepEveryWayAndVertexThroughSaveAndHistory()
    {
        var doc = Areas();
        var before = doc.Items.Values.ToArray();
        var edit = new TopologyEdit(doc, [A, B]);
        edit.Combine();
        edit.Apply();
        var key = Assert.Single(edit.Focus);
        Assert.Equal(Kind.Relation, key.Type);
        var relation = doc.Items[key];
        Assert.Equal("Library", relation.Get("name"));
        Assert.Equal("yes", relation.Get("building"));
        Assert.Equal([new Member(A, "outer"), new Member(B, "outer")], relation.Members.ToArray());
        Assert.Empty(doc.Removed);
        Assert.All(before, f => Assert.Equal(f.Nodes.ToArray(), doc.Items[f.Key].Nodes.ToArray()));
        Assert.False(doc.Index.Shapes[A].IsArea);
        Assert.Equal(2, Osm.RelationRings(doc, relation).Length);
        using var xml = new MemoryStream();
        Osm.Write(xml, doc.Snapshot(false), false);
        xml.Position = 0;
        var copy = new Document();
        copy.Merge(Osm.Read(xml));
        Assert.Equal(2, Osm.RelationRings(copy, copy.Items[key]).Length);
        Assert.All(before, f => Assert.Equal(f.Nodes.ToArray(), copy.Items[f.Key].Nodes.ToArray()));
        doc.History(false);
        Assert.False(doc.Dirty);
        Assert.True(doc.Index.Shapes[A].IsArea);
        doc.History(true);
        Assert.Equal(2, Osm.RelationRings(doc, doc.Items[key]).Length);
    }

    [Fact]
    public void JoiningReversedMemberSegmentsRespectsHolesAndMissingData()
    {
        var doc = Areas();
        var end = new Key(Kind.Way, 3);
        var hole = new Key(Kind.Way, 4);
        var relation = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(hole, "inner"), new(A, "outer"), new(end, "outer")]
        );
        doc.Commit([doc.Items[A] with { Nodes = [1, 2, 3] }]);
        doc.Merge([
            relation,
            new(hole, 1, default, [7, 8, 9, 7]),
            new(Key.N(7), 1, new(20, 20), []),
            new(Key.N(8), 1, new(30, 20), []),
            new(Key.N(9), 1, new(20, 30), []),
        ]);
        Assert.Empty(Osm.RelationRings(doc, relation));
        var partial = Osm.LoadedRelationGeometry(doc, relation);
        Assert.True(partial.Inverted);
        Assert.Single(partial.Rings);
        Assert.Single(partial.Paths);
        doc.SetFeatureRules(null, null, Cartography.Priority, f => RelationLayer.Geometry(doc, f));
        bool Pick(Point p) => doc.Index.Pick(p, 0.1, areaInset: 4)?.Data.Key == Group;
        Assert.False(Pick(new(22, 22)));
        Assert.True(Pick(new(18, 22)));
        Assert.False(Pick(new(10, 22)));
        doc.Merge([new(end, 1, default, [1, 3])]);
        Assert.False(Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]).Inverted);
        Assert.Empty(Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]).Paths);
        Assert.Equal(2, Assert.IsType<MultipartShape>(doc.Index.RelationShapes[Group]).Rings.Length);
        var rings = Osm.RelationRings(doc, relation);
        Assert.Equal(2, rings.Length);
        Assert.Equal(2, rings.Count(r => Shape.Inside(new Point(22, 22), r)));
        Assert.Single(rings, r => Shape.Inside(new Point(15, 15), r));
        Assert.Empty(
            Osm.RelationRings(
                doc,
                relation with
                {
                    Members = relation.Members.SetItem(0, new(hole, "outer")),
                }
            )
        );
    }

    [Fact]
    public void NestedRelationsPreserveOrderedRepeatedMembersAndPreventNewCycles()
    {
        var doc = Areas();
        var parent = new Key(Kind.Relation, 2);
        var route = new Feature(Group, 1, default, [], new() { ["type"] = "route" }, [new(B, "forward")]);
        doc.Merge([
            route,
            new(parent, 1, default, [], new() { ["type"] = "route_master" }, [new(Group, "")]),
        ]);
        var updated = RelationBrowser.AddMembers(doc, route, [A, B], "backward");
        doc.Commit([updated]);
        Assert.Equal([B, A, B], updated.Members.Select(m => m.Ref));
        Assert.Equal([B, A], Osm.Parts(doc, [parent]).Select(f => f.Key));
        Assert.Throws<InvalidOperationException>(() =>
            RelationBrowser.AddMembers(doc, updated, [parent], "")
        );
        doc.History(false);
        Assert.Single(doc.Items[Group].Members);
    }

    [Fact]
    public void AutomaticRolesRepairNestingWithoutChangingOrderOrTags()
    {
        var doc = Areas();
        doc.Commit([
            doc.Items[Key.N(4)] with
            {
                Position = new(20, 20),
            },
            doc.Items[Key.N(5)] with
            {
                Position = new(30, 20),
            },
            doc.Items[Key.N(6)] with
            {
                Position = new(20, 30),
            },
        ]);
        var relation = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "multipolygon", ["name"] = "Park" }
        );
        var added = RelationBrowser.AddMembers(doc, relation, [B, A], "");
        Assert.Equal([new Member(B, "inner"), new Member(A, "outer")], added.Members.ToArray());
        var wrong = added with { Members = added.Members.SetItem(0, new(B, "outer")) };
        Assert.Empty(Osm.RelationRings(doc, wrong));
        var repaired = Osm.InferMultipolygonRoles(doc, wrong)!;
        Assert.Equal(added.Members.ToArray(), repaired.Members.ToArray());
        Assert.Equal("Park", repaired.Get("name"));
        Assert.Equal(2, Osm.RelationRings(doc, repaired).Length);
        Assert.Throws<InvalidOperationException>(() => RelationBrowser.AddMembers(doc, added, [A], "outer"));
    }

    [Fact]
    public void CornerContactKeepsBothOutlinesInOneRelation()
    {
        var doc = Areas();
        doc.Commit([doc.Items[B] with { Nodes = [2, 5, 6, 2] }]);
        var edit = new TopologyEdit(doc, [A, B]);
        edit.Combine();
        edit.Apply();
        var relation = doc.Items[Assert.Single(edit.Focus)];
        Assert.Equal(2, Osm.RelationRings(doc, relation).Length);
        Assert.All(relation.Members, m => Assert.Equal("outer", m.Role));
        Assert.Contains(2L, doc.Items[A].Nodes);
        Assert.Contains(2L, doc.Items[B].Nodes);
    }

    [Fact]
    public void MembershipChangesRefreshAnOtherwiseUnchangedWay()
    {
        var doc = Areas();
        doc.Commit([doc.Items[A] with { Tags = new Dictionary<string, string>() }]);
        var relation = new Feature(
            Group,
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(A, "outer")]
        );
        doc.Merge([relation]);
        Assert.False(doc.Index.Shapes[A].IsArea);
        doc.Commit([], relation);
        Assert.True(doc.Index.Shapes[A].IsArea);
        doc.History(false);
        Assert.False(doc.Index.Shapes[A].IsArea);
    }
}

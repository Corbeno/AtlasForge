namespace AtlasForge.Tests;

public class AdvancedEditTests
{
    static readonly Key A = new(Kind.Way, 10);
    static readonly Key B = new(Kind.Way, 11);
    static readonly Key R = new(Kind.Relation, 20);

    static Feature Relation(string type, params Member[] members) =>
        new(R, 3, default, [], new() { ["type"] = type }, members);

    static Document Map(Feature a, Feature b, Feature? relation = null)
    {
        var doc = new Document();
        doc.Merge([
            new(Key.N(1), 1, new(10, 10), []),
            new(Key.N(2), 1, new(50, 10), []),
            new(Key.N(3), 1, new(50, 50), []),
            new(Key.N(4), 1, new(10, 50), []),
            new(Key.N(5), 1, new(15, 30), []),
            new(Key.N(6), 1, new(20, 30), []),
            new(Key.N(7), 1, new(20, 40), []),
            new(Key.N(8), 1, new(15, 40), []),
            a,
            b,
        ]);
        if (relation != null)
            doc.Merge([relation]);
        return doc;
    }

    static Document Areas(Feature? relation = null) =>
        Map(
            new(A, 4, default, [1, 2, 3, 4, 1], new() { ["landuse"] = "forest" }),
            new(B, 1, default, [5, 6, 7, 8, 5], new() { ["natural"] = "water" }),
            relation
        );

    static void RoundTrip(Document doc, SelectionEdit edit)
    {
        var before = doc.Items.ToDictionary();
        var count = doc.UndoCount;
        edit.Apply();
        Assert.Equal(count + 1, doc.UndoCount);
        var after = doc.Items.ToDictionary();
        doc.History(false);
        Assert.Equal(before, doc.Items);
        doc.History(true);
        Assert.Equal(after, doc.Items);
    }

    [Theory]
    [InlineData("geometry.tools", "Square")]
    [InlineData("area.tools", "editing.updateMultipolygon")]
    [InlineData("topology", "Combine")]
    public void SelectionCommandsHaveIndependentOwners(string plugin, string command)
    {
        var entries = BundledPlugins.Create();
        foreach (var entry in entries)
            entry.Enabled = entry.Id == "editing" || entry.Id == plugin;
        var registry = new PluginRegistry();
        registry.Start(entries, Path.GetTempPath());
        Assert.True(registry.HasCommand(command));
        Assert.True(registry.HasCommand("Point"));
        Assert.Equal(plugin == "geometry.tools", registry.HasCommand("Straighten"));
        Assert.Equal(plugin == "area.tools", registry.HasCommand("editing.splitObject"));
        Assert.Equal(plugin == "topology", registry.HasCommand("editing.intersections"));
    }

    [Fact]
    public void AStaleEditCannotOverwriteAnInterveningChange()
    {
        var doc = Areas();
        var edit = new AreaEdit(doc, [Key.N(1), Key.N(3)]);
        edit.SplitObject();
        doc.Commit([doc.Node(new(1, 1))]);
        Assert.Throws<InvalidOperationException>(() => edit.Apply());
        Assert.Equal(1, doc.UndoCount);
        Assert.Equal(5, doc.Items[A].Nodes.Length);
    }

    [Fact]
    public void CurrentMultipolygonStagesNoChanges()
    {
        var doc = Areas(Relation("multipolygon", new Member(A, "outer")));
        var first = new AreaEdit(doc, [R]);
        first.UpdateMultipolygon();
        first.Apply();
        var repeat = new AreaEdit(doc, [R]);
        repeat.UpdateMultipolygon();
        Assert.False(repeat.HasChanges);
        Assert.Equal(1, doc.UndoCount);
    }

    [Fact]
    public void ReplacementRetainsIdentityTagsAndParents()
    {
        var doc = Map(
            new(A, 4, default, [1, 2, 3, 4, 1], new() { ["building"] = "yes" }),
            new(B, 1, default, [5, 6, 7, 8, 5], new() { ["name"] = "Library" }),
            Relation("site", new Member(A, "building"))
        );
        var edit = new TopologyEdit(doc, [A, B]);
        edit.ReplaceGeometry();
        RoundTrip(doc, edit);
        Assert.Equal(4, doc.Items[A].Version);
        Assert.Equal("yes", doc.Items[A].Get("building"));
        Assert.Equal("Library", doc.Items[A].Get("name"));
        Assert.Equal(A, doc.Items[R].Members.Single().Ref);
        Assert.Null(doc.Find(B));
        Assert.Null(doc.Find(Key.N(1)));
        Assert.Equal(5, doc.Items[A].Nodes[0]);
    }

    [Fact]
    public void ReplacementDoesNotOrphanSharedNodesOrStealDonorMembership()
    {
        var doc = Map(new(A, 2, default, [1, 2, 3]), new(B, 1, default, [5, 6]));
        doc.Merge([new(new Key(Kind.Way, 12), 1, default, [2, 4])]);
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [A, B]).ReplaceGeometry());
        doc.Merge([Relation("site", new Member(B, "outline"))]);
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [A, B]).ReplaceGeometry());
        Assert.Equal(0, doc.UndoCount);
    }

    [Fact]
    public void MembershipReplacesEveryOccurrenceKeepingRolesAndOrder()
    {
        var doc = Areas(Relation("site", new(A, "one"), new(Key.N(2), "point"), new(A, "two")));
        var edit = new TopologyEdit(doc, [A, B]);
        edit.ReplaceMembership();
        RoundTrip(doc, edit);
        Assert.Equal(
            new Member[] { new(B, "one"), new(Key.N(2), "point"), new(B, "two") },
            doc.Items[R].Members
        );
        Assert.NotNull(doc.Find(A));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ObjectSplitClosesBothPiecesAndAssignsHoles(bool multi)
    {
        var doc = Areas(multi ? Relation("multipolygon", new(A, "outer"), new(B, "inner")) : null);
        var edit = new AreaEdit(doc, [Key.N(1), Key.N(3)]);
        edit.SplitObject();
        RoundTrip(doc, edit);
        Assert.Equal(2, edit.Focus.Count);
        if (multi)
        {
            Assert.Single(Osm.RelationRings(doc, doc.Items[R]));
            var other = doc.Items[edit.Focus[1]];
            Assert.Equal(2, Osm.RelationRings(doc, other).Length);
            Assert.Contains(new Member(B, "inner"), other.Members);
        }
        else
            foreach (var key in edit.Focus)
            {
                Assert.True(doc.Items[key].Closed);
                Assert.Equal(4, doc.Items[key].Nodes.Length);
                Assert.Equal("forest", doc.Items[key].Get("landuse"));
            }
    }

    [Fact]
    public void MultipolygonUpdateInfersAddedHoleAndMigratesOuterTags()
    {
        var doc = Areas(Relation("multipolygon", new Member(A, "outer")));
        var edit = new AreaEdit(doc, [R, B]);
        edit.UpdateMultipolygon();
        RoundTrip(doc, edit);
        Assert.Equal("forest", doc.Items[R].Get("landuse"));
        Assert.Empty(doc.Items[A].Tags);
        Assert.Equal("water", doc.Items[B].Get("natural"));
        Assert.Contains(new Member(B, "inner"), doc.Items[R].Members);
        Assert.Equal(2, Osm.RelationRings(doc, doc.Items[R]).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClippingPreservesMaskAndCreatesHoleWhenNeeded(bool subtract)
    {
        var doc = Areas();
        var mask = doc.Items[B];
        var edit = new AreaEdit(doc, [A, B]);
        await edit.OverlayAreaAsync(subtract, default);
        RoundTrip(doc, edit);
        Assert.Equal(mask, doc.Items[B]);
        var result = doc.Items[edit.Focus.Single()];
        Assert.Equal("forest", result.Get("landuse"));
        if (subtract)
        {
            Assert.Equal(2, Osm.RelationRings(doc, result).Length);
            Assert.Contains(new Member(B, "inner"), result.Members);
        }
        else
            Assert.Equal(doc.Index.Shapes[B].Box, doc.Index.Shapes[A].Box);
    }

    [Theory]
    [InlineData("route", "backward")]
    [InlineData("route", "forward")]
    [InlineData("route", "")]
    [InlineData("boundary", "outer")]
    [InlineData("multipolygon", "outer")]
    public void SplitAndRecombineMemberPreservesRoleAndTraversal(string type, string role)
    {
        var doc = Map(
            new(A, 1, default, [1, 2, 3]),
            new(B, 1, default, [3, 4, 1]),
            Relation(type, new(A, role), new(B, role))
        );
        var edit = new TopologyEdit(doc, [A, Key.N(2)]);
        edit.Split();
        RoundTrip(doc, edit);
        var pieces = doc.Items[R].Members;
        Assert.Equal(3, pieces.Length);
        Assert.Equal(role == "backward" ? edit.Focus[1] : A, pieces[0].Ref);
        Assert.All(pieces, m => Assert.Equal(role, m.Role));
        var join = new TopologyEdit(doc, edit.Focus);
        join.Combine();
        RoundTrip(doc, join);
        Assert.Equal(new Member[] { new(A, role), new(B, role) }, doc.Items[R].Members);
    }

    [Fact]
    public void DirectSplitAndCombinePreserveTurnApproach()
    {
        var doc = Map(
            new(A, 1, default, [1, 2, 3]),
            new(B, 1, default, [3, 4]),
            Relation("restriction", new(A, "from"), new(Key.N(3), "via"), new(B, "to"))
        );
        var edit = new RefinementEdit(doc, [A]);
        edit.SplitHere(new(30, 10), 1);
        RoundTrip(doc, edit);
        Assert.Equal(edit.Focus[1], doc.Items[R].Members[0].Ref);
        var join = new TopologyEdit(doc, edit.Focus);
        join.Combine();
        RoundTrip(doc, join);
        Assert.Equal(A, doc.Items[R].Members[0].Ref);
        Assert.True(Osm.RestrictionConnected(doc.Items[R], doc.Items));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("forward", false)]
    [InlineData("backward", true)]
    public void SplitRouteLooksPastStopsAndRespectsExplicitDirection(string role, bool reverse)
    {
        var doc = Map(
            new(A, 1, default, [1, 2, 3]),
            new(B, 1, default, [4, 3]),
            Relation("route", new(B, ""), new(Key.N(5), "stop"), new(A, role))
        );
        var edit = new TopologyEdit(doc, [A, Key.N(2)]);
        edit.Split();
        RoundTrip(doc, edit);
        var members = doc.Items[R].Members;
        Assert.Equal(new Member(Key.N(5), "stop"), members[1]);
        Assert.Equal(new Member(reverse ? edit.Focus[1] : A, role), members[2]);
        Assert.Equal(new Member(reverse ? A : edit.Focus[1], role), members[3]);
    }

    [Fact]
    public void SplitMultipleRouteWaysUsesTheStagedNeighbors()
    {
        var doc = Map(
            new(A, 1, default, [1, 2, 3]),
            new(B, 1, default, [4, 5, 3]),
            Relation("route", new(A, ""), new(B, ""))
        );
        var edit = new TopologyEdit(doc, [A, B, Key.N(2), Key.N(5)]);
        edit.Split();
        RoundTrip(doc, edit);
        Assert.Equal(new[] { A, edit.Focus[1], edit.Focus[3], B }, doc.Items[R].Members.Select(m => m.Ref));
    }

    [Fact]
    public void SplitViaWayFollowsRestrictionFromApproachToExit()
    {
        var via = new Key(Kind.Way, 12);
        var doc = Map(
            new(A, 1, default, [1, 2]),
            new(B, 1, default, [4, 5]),
            Relation("restriction", new(A, "from"), new(via, "via"), new(B, "to"))
        );
        doc.Merge([new(via, 1, default, [4, 3, 2])]);
        var edit = new TopologyEdit(doc, [via, Key.N(3)]);
        edit.Split();
        RoundTrip(doc, edit);
        Assert.Equal(edit.Focus[1], doc.Items[R].Members[1].Ref);
        Assert.True(Osm.RestrictionConnected(doc.Items[R], doc.Items));
        var join = new TopologyEdit(doc, edit.Focus);
        join.Combine();
        RoundTrip(doc, join);
        Assert.Equal(via, doc.Items[R].Members[1].Ref);
    }

    [Fact]
    public void RefuseACutThroughAHole()
    {
        var doc = Areas(Relation("multipolygon", new(A, "outer"), new(B, "inner")));
        doc.Commit([doc.Items[Key.N(6)] with { Position = new Point(40, 20) }]);
        var before = doc.UndoCount;
        Assert.Throws<InvalidOperationException>(() => new AreaEdit(doc, [Key.N(1), Key.N(3)]).SplitObject());
        Assert.Equal(before, doc.UndoCount);
    }

    [Fact]
    public void RefusePartialRouteAndUnloadedMembership()
    {
        var doc = Map(
            new(A, 1, default, [1, 2, 3]),
            new(B, 1, default, [3, 4]),
            Relation("route", new Member(A, ""))
        );
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [A, B]).Combine());
        doc.Merge([
            new(
                new Key(Kind.Relation, 21),
                1,
                default,
                [],
                new() { ["type"] = "route" },
                [new(A, ""), new(new Key(Kind.Way, 999), "")]
            ),
        ]);
        Assert.Throws<InvalidOperationException>(() => new TopologyEdit(doc, [A, Key.N(2)]).Split());
        Assert.Equal(0, doc.UndoCount);
    }
}

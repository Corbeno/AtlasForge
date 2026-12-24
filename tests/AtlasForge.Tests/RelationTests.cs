using AtlasForge.Core;
using Avalonia;

namespace AtlasForge.Tests;

public class RelationTests
{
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
    public void SeparateAreasKeepEveryWayAndVertexThroughSaveAndHistory()
    {
        var doc = Areas();
        var before = doc.Items.Values.ToArray();
        var edit = new FeatureEdit(doc, [A, B]);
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
        doc.Merge([new(end, 1, default, [1, 3])]);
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
        var updated = EditingPlugin.AddMembers(doc, route, [A, B], "backward");
        doc.Commit([updated]);
        Assert.Equal([B, A, B], updated.Members.Select(m => m.Ref));
        Assert.Equal([B, A], Osm.Parts(doc, [parent]).Select(f => f.Key));
        Assert.Throws<InvalidOperationException>(() => EditingPlugin.AddMembers(doc, updated, [parent], ""));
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
        var added = EditingPlugin.AddMembers(doc, relation, [B, A], "");
        Assert.Equal([new Member(B, "inner"), new Member(A, "outer")], added.Members.ToArray());
        var wrong = added with { Members = added.Members.SetItem(0, new(B, "outer")) };
        Assert.Empty(Osm.RelationRings(doc, wrong));
        var repaired = EditingPlugin.InferRoles(doc, wrong)!;
        Assert.Equal(added.Members.ToArray(), repaired.Members.ToArray());
        Assert.Equal("Park", repaired.Get("name"));
        Assert.Equal(2, Osm.RelationRings(doc, repaired).Length);
        Assert.Throws<InvalidOperationException>(() => EditingPlugin.AddMembers(doc, added, [A], "outer"));
    }

    [Fact]
    public void CornerContactKeepsBothOutlinesInOneRelation()
    {
        var doc = Areas();
        doc.Commit([doc.Items[B] with { Nodes = [2, 5, 6, 2] }]);
        var edit = new FeatureEdit(doc, [A, B]);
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

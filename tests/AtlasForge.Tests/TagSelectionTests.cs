namespace AtlasForge.Tests;

public class TagSelectionTests
{
    readonly Feature first = new(
        Key.N(1),
        1,
        new(1, 2),
        [],
        new()
        {
            ["name"] = "A",
            ["amenity"] = "bench",
            ["colour"] = "red",
        }
    );
    readonly Feature second = new(
        Key.N(2),
        1,
        new(2, 3),
        [],
        new() { ["name"] = "B", ["amenity"] = "bench" }
    );

    [Fact]
    public void SharedMixedAndMissingTagsAreDistinctAndOnlyChangedKeysAreApplied()
    {
        var doc = new Document();
        doc.Merge([first, second]);
        var group = new TagSelection(doc, [first.Key, second.Key]);
        Assert.Equal("bench", group.Fields["amenity"].Shared(2));
        Assert.Null(group.Fields["name"].Shared(2));
        Assert.Null(group.Fields["colour"].Shared(2));
        Assert.Equal(1, group.Fields["colour"].Present);
        group.Commit(
            doc,
            new Dictionary<string, string?>
            {
                ["amenity"] = "seat",
                ["colour"] = null,
                ["material"] = "wood",
            },
            "tags"
        );
        Assert.Equal(1, doc.UndoCount);
        foreach (var original in new[] { first, second })
        {
            var current = doc.Items[original.Key];
            Assert.Equal("seat", current.Get("amenity"));
            Assert.Equal("wood", current.Get("material"));
            Assert.Equal(original.Get("name"), current.Get("name"));
            Assert.DoesNotContain("colour", current.Tags.Keys);
            Assert.Equal(original.Position, current.Position);
        }
        doc.History(false);
        Assert.Equal(first, doc.Items[first.Key]);
        Assert.Equal(second, doc.Items[second.Key]);
    }

    [Fact]
    public void MixedKindsKeepGeometryAndSkipUnchangedFeatures()
    {
        var doc = new Document();
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2]);
        var relation = new Feature(new(Kind.Relation, 1), 1, default, [], members: [new(way.Key, "outer")]);
        doc.Merge([first, second, way, relation]);
        var group = new TagSelection(doc, [first.Key, way.Key, relation.Key]);
        group.Commit(doc, new Dictionary<string, string?> { ["name"] = "A" }, "tags");
        Assert.Same(first, doc.Items[first.Key]);
        Assert.Equal("A", doc.Items[way.Key].Get("name"));
        Assert.Equal("A", doc.Items[relation.Key].Get("name"));
        Assert.Equal(way.Nodes, doc.Items[way.Key].Nodes);
        Assert.Equal(relation.Members, doc.Items[relation.Key].Members);
        Assert.Same(second, doc.Items[second.Key]);
    }

    [Fact]
    public void StaleSelectionRejectsTheWholeEdit()
    {
        var doc = new Document();
        doc.Merge([first, second]);
        var group = new TagSelection(doc, [first.Key, second.Key]);
        doc.Commit([second with { Position = new(8, 9) }]);
        Assert.Throws<InvalidOperationException>(() =>
            group.Commit(doc, new Dictionary<string, string?> { ["name"] = "C" }, "tags")
        );
        Assert.Same(first, doc.Items[first.Key]);
        Assert.Equal("B", doc.Items[second.Key].Get("name"));
    }
}

namespace AtlasForge.Tests;

public class ValidationTests
{
    [Fact]
    public void AFailingRuleDoesNotStopOtherChecks()
    {
        var calls = 0;
        var results = ValidationResults.Scan(
            [Node(1, 10, 10), Node(2, 20, 20)],
            default,
            _ => new ValidationBatch(_ =>
            {
                calls++;
                throw new InvalidOperationException("test");
            }),
            _ => new ValidationBatch(f => [new(f.Key, "Custom", "Review", false)])
        );
        Assert.True(results.Incomplete);
        Assert.Equal(1, calls);
        Assert.Equal(2, results.Count);
    }

    static Feature Node(long id, double x, double y) => new(Key.N(id), 1, new(x, y), []);

    static OsmIssue[] CheckTags(Dictionary<string, string> tags)
    {
        var point = Node(1, 1, 1) with { Tags = tags };
        return OsmValidator
            .Validate(point, new Dictionary<Key, Feature> { { point.Key, point } }, false)
            .ToArray();
    }

    [Fact]
    public void IdDeprecationsMatchValuesWildcardsAndCombinations()
    {
        var simple = Assert.Single(CheckTags(new() { ["amenity"] = "toilet" }));
        Assert.Equal("Outdated tags", simple.Category);
        Assert.Contains("amenity=toilets", simple.Message);
        Assert.Empty(CheckTags(new() { ["amenity"] = "toilets" }));
        Assert.Contains(
            "access=customers",
            Assert.Single(CheckTags(new() { ["access"] = "yes;customer" })).Message
        );
        Assert.Empty(CheckTags(new() { ["capacity"] = "3" }));
        var bench = new Dictionary<string, string> { { "amenity", "bench" }, { "capacity", "3" } };
        Assert.Contains("seats=3", Assert.Single(CheckTags(bench)).Message);
        bench["seats"] = "4";
        Assert.Empty(CheckTags(bench));
        bench["seats"] = "3";
        Assert.False(Assert.Single(CheckTags(bench)).Error);
    }

    [Fact]
    public void IdConflictsRespectNegativeValuesAndTranslatedNames()
    {
        Assert.Empty(CheckTags(new() { ["name"] = "Park", ["noname"] = "no" }));
        Assert.Equal(
            "Conflicting tags",
            Assert.Single(CheckTags(new() { ["name"] = "Park", ["noname"] = "yes" })).Category
        );
        Assert.Equal(
            "Conflicting tags",
            Assert.Single(CheckTags(new() { ["name:en"] = "Park", ["not:name"] = "Garden;Park" })).Category
        );
        Assert.Empty(CheckTags(new() { ["name"] = "Park", ["not:name"] = "Garden" }));
    }

    [Fact]
    public void PartialRelationsWaitForGeometryButStillCheckLocalReferencesAndRoles()
    {
        var doc = new Document();
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2]);
        var relation = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(way.Key, "outer")]
        );
        doc.Merge([relation]);
        var results = ValidationResults.Scan([relation], default, ValidationPlugin.Rules());
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        Assert.Empty(results.Issues);
        doc.Merge([way, Node(1, 1, 1)]);
        Assert.Empty(results.Issues);
        doc.Merge([Node(2, 2, 2)]);
        Assert.Equal("Invalid multipolygons", Assert.Single(results.Issues).Category);

        var partial = relation with
        {
            Members = [new(way.Key, ""), new(new(Kind.Way, 2), "outer"), new(new(Kind.Way, -3), "inner")],
        };
        var issues = OsmValidator.Validate(partial, doc.Items, false).ToArray();
        Assert.Equal(["Missing roles", "Missing local members"], issues.Select(i => i.Category));
        Assert.True(issues[1].Error);
    }

    [Fact]
    public void MovingVertexRechecksAreaAndRelationThroughUndoRedo()
    {
        var doc = new Document();
        var corner = Node(3, 20, 20);
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2, 3, 4, 1]);
        var relation = new Feature(
            new(Kind.Relation, 1),
            1,
            default,
            [],
            new() { ["type"] = "multipolygon" },
            [new(way.Key, "outer")]
        );
        doc.Merge([Node(1, 10, 10), Node(2, 20, 10), corner, Node(4, 10, 20), way, relation]);
        var results = new ValidationResults();
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        doc.Commit([corner with { Position = new(15, 5) }]);
        Assert.Equal(2, results.Errors);
        Assert.Equal([way.Key, relation.Key], results.Issues.Select(i => i.Key));
        Assert.Equal(["Invalid areas", "Invalid multipolygons"], results.Groups.Select(g => g.Min!.Category));
        doc.History(false);
        Assert.Empty(results.Issues);
        doc.History(true);
        Assert.Equal(2, results.Errors);
        doc.Commit([corner]);
        Assert.Empty(results.Issues);
    }

    [Fact]
    public void ScanDistinguishesPartialExtractsFromMissingLocalNodes()
    {
        var doc = new Document();
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2], new() { ["barrier"] = "fence" });
        doc.Merge([Node(1, 1, 1), way]);
        var results = ValidationResults.Scan(doc.Items.Values.ToArray(), default, ValidationPlugin.Rules());
        Assert.False(Assert.Single(results.Issues).Error);
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        doc.Merge([Node(2, 2, 2)]);
        Assert.Empty(results.Issues);
        Assert.True(
            Assert.Single(OsmValidator.Validate(way with { Nodes = [1, -2] }, doc.Items, false)).Error
        );
    }

    [Fact]
    public void RemovingWayFlagsUnusedNodesAndUndoClearsThem()
    {
        var doc = new Document();
        var way = new Feature(new(Kind.Way, 1), 1, default, [1, 2], new() { ["barrier"] = "fence" });
        doc.Merge([Node(1, 1, 1), Node(2, 2, 2), way, Node(3, 3, 3)]);
        var results = new ValidationResults();
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        doc.Commit([], way);
        Assert.Equal([Key.N(1), Key.N(2)], results.Issues.Select(i => i.Key));
        doc.History(false);
        Assert.Empty(results.Issues);
        Assert.Equal(
            Key.N(3),
            Assert
                .Single(
                    ValidationResults
                        .Scan(doc.Items.Values.ToArray(), default, ValidationPlugin.Rules())
                        .Issues
                )
                .Key
        );
    }

    [Fact]
    public void CategoriesCombineDifferentMessagesAndTrackCorrections()
    {
        var doc = new Document();
        var first = Node(1, 1, 1) with
        {
            Tags = new Dictionary<string, string> { ["name"] = " Cafe", ["amenity"] = "restaurant" },
        };
        var second = Node(2, 2, 2) with { Tags = new Dictionary<string, string> { ["shop"] = "books " } };
        doc.Merge([first, second]);
        var results = ValidationResults.Scan(doc.Items.Values.ToArray(), default, ValidationPlugin.Rules());
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        Assert.Equal(2, Assert.Single(results.Groups).Count);
        doc.Commit([
            first with
            {
                Tags = new Dictionary<string, string> { ["name"] = "", ["amenity"] = "restaurant" },
            },
        ]);
        Assert.Equal(["Empty tags", "Tag whitespace"], results.Groups.Select(g => g.Min!.Category));
        Assert.Equal(1, results.Errors);
        doc.History(false);
        Assert.Equal(0, results.Errors);
        Assert.Equal(2, Assert.Single(results.Groups).Count);
    }

    [Fact]
    public void ScanReportsBadTagsOpenBuildingsAndCollapsedSegments()
    {
        var way = new Feature(
            new(Kind.Way, 1),
            1,
            default,
            [1, 2],
            new()
            {
                ["building"] = "yes",
                ["name"] = new string('a', 256),
                ["fixme"] = "survey",
            }
        );
        Feature[] features = [Node(1, 1, 1), Node(2, 1, 1), way];
        var results = ValidationResults.Scan(features, default, ValidationPlugin.Rules());
        Assert.Equal(3, results.Errors);
        Assert.Equal(4, results.Count);
        Assert.False(results.Issues.Last().Error);
        Assert.Throws<OperationCanceledException>(() => ValidationResults.Scan(features, new(true)));
    }
}

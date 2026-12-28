namespace AtlasForge.Tests;

public class NetworkValidationTests
{
    static readonly Point Origin = Mercator.Project(0, 0);

    static Feature Node(long id, double x, double y, Dictionary<string, string>? tags = null) =>
        new(Key.N(id), 1, Origin + new Point(x, y) / Mercator.Meters(Origin), [], tags);

    static Feature Road(long id, long[] nodes, Dictionary<string, string>? tags = null) =>
        new(new(Kind.Way, id), 1, default, nodes, tags ?? new() { ["highway"] = "residential" });

    internal static ValidationResults Watch(Document doc)
    {
        var results = ValidationResults.Scan(doc.Items.Values.ToArray(), default, ValidationPlugin.Rules());
        doc.Changed += change => results.Update(doc, change, ValidationPlugin.Rules());
        return results;
    }

    [Fact]
    public void IslandsMergeSplitAndReconnectThroughUndo()
    {
        var doc = new Document();
        var end = Node(4, 100, 0);
        var a = Road(1, [1, 2]);
        var b = Road(2, [3, 4]);
        doc.Merge([Node(1, 0, 0), Node(2, 20, 0), Node(3, 60, 0), end, a, b]);
        var results = Watch(doc);
        Assert.Equal(2, results.Issues.Count(i => i.Category == "Disconnected roads"));
        var join = Road(-1, [2, 3]);
        doc.Commit([join]);
        var island = Assert.Single(results.Issues);
        Assert.Equal(3, results.Selection(island).Length);
        doc.Commit([end with { Tags = new Dictionary<string, string> { { "entrance", "yes" } } }]);
        Assert.Empty(results.Issues);
        doc.History(false);
        Assert.Equal(3, results.Selection(Assert.Single(results.Issues)).Length);
        doc.History(false);
        Assert.Equal(2, results.Count);
        doc.History(true);
        Assert.Single(results.Issues);
    }

    [Fact]
    public void UnloadedEdgesAndLargeNetworksDoNotCreateFalseIslands()
    {
        var features = Enumerable
            .Range(1, 101)
            .Select(i => Node(i, 10 * i, 0))
            .Concat(Enumerable.Range(1, 100).Select(i => Road(i, [i, i + 1])))
            .ToArray();
        Assert.Empty(ValidationResults.Scan(features, default, ValidationPlugin.Rules()).Issues);
        Assert.Empty(
            ValidationResults
                .Scan(
                    [features[0], features[1], features[101]],
                    default,
                    ValidationPlugin.Rules(p => p.X < features[1].Position.X)
                )
                .Issues
        );
    }

    [Fact]
    public void ExtensionCrossingAndBridgeRefreshBothWays()
    {
        var doc = new Document();
        var tip = Node(2, 0, -3);
        var cross = Road(12, [3, 4]);
        doc.Merge([Node(1, 0, -20), tip, Node(3, -10, 0), Node(4, 10, 0), Road(11, [1, 2]), cross]);
        var results = Watch(doc);
        Assert.Contains(results.Issues, i => i.Category == "Almost junctions");
        doc.Commit([tip with { Tags = new Dictionary<string, string> { { "noexit", "yes" } } }]);
        Assert.DoesNotContain(results.Issues, i => i.Category == "Almost junctions");
        doc.Commit([Node(2, 0, 8)]);
        Assert.Single(results.Issues, i => i.Category == "Crossing ways");
        Assert.DoesNotContain(results.Issues, i => i.Category == "Almost junctions");
        doc.Commit([Road(12, [3, 4], new() { ["highway"] = "residential", ["bridge"] = "yes" })]);
        Assert.DoesNotContain(results.Issues, i => i.Category == "Crossing ways");
        doc.History(false);
        Assert.Single(results.Issues, i => i.Category == "Crossing ways");
        doc.Commit([Node(2, 0, 0), Road(12, [3, 2, 4])]);
        Assert.DoesNotContain(results.Issues, i => i.Category is "Crossing ways" or "Almost junctions");
        Assert.Equal(2, results.Selection(Assert.Single(results.Issues)).Length);
    }

    [Fact]
    public void LongRoadCrossingAndLoadedCoverage()
    {
        var road = Road(10, [1, 2]);
        var longRoad = Road(20, Enumerable.Range(10, 130).Select(i => (long)i).ToArray());
        var doc = new Document();
        doc.Merge([
            Node(1, -20, 0),
            Node(2, 20, 0),
            road,
            longRoad,
            .. longRoad.Nodes.Select(id => Node(id, 0, id - 75.5)),
        ]);
        var validator = new OsmValidator(doc);
        Assert.Single(validator.Validate(road), i => i.Category == "Crossing ways");
        Assert.DoesNotContain(validator.Validate(longRoad), i => i.Category == "Crossing ways");
        var detached = Node(500, 90, 90);
        doc.Merge([detached]);
        Assert.Empty(new OsmValidator(doc, _ => false).Validate(detached));
        Assert.Equal(
            "Untagged objects",
            Assert.Single(new OsmValidator(doc, _ => true).Validate(detached)).Category
        );
    }

    [Fact]
    public void ReversingOneWayRemovesConflictingFlow()
    {
        var doc = new Document();
        Feature Directed(long id, long[] nodes, string direction) =>
            Road(id, nodes, new() { ["highway"] = "service", ["oneway"] = direction });
        doc.Merge([
            Node(1, 0, 0, new() { ["entrance"] = "main" }),
            Node(2, 10, 0),
            Node(3, 20, 0, new() { ["amenity"] = "parking_entrance" }),
            Directed(1, [1, 2], "yes"),
            Directed(2, [3, 2], "yes"),
        ]);
        var results = Watch(doc);
        Assert.Equal(2, results.Issues.Count(i => i.Category == "Impossible one-ways"));
        doc.Commit([Directed(2, [3, 2], "-1")]);
        Assert.Empty(results.Issues);
    }

    [Fact]
    public void SpringAndDrainExemptionsFollowWaterFlow()
    {
        var doc = new Document();
        var reverse = Road(1, [1, 2], new() { ["waterway"] = "stream", ["oneway"] = "-1" });
        doc.Merge([
            Node(1, 0, 0, new() { ["manhole"] = "drain" }),
            Node(2, 20, 0, new() { ["natural"] = "spring" }),
            Node(3, 10, 5),
            reverse,
            Road(2, [2, 3, 1], new() { ["waterway"] = "stream" }),
        ]);
        var results = Watch(doc);
        Assert.DoesNotContain(results.Issues, i => i.Category == "Impossible one-ways");
        doc.Commit([Node(1, 0, 0), Node(2, 20, 0)]);
        Assert.Equal(
            2,
            results.Issues.Count(i => i.Key == reverse.Key && i.Category == "Impossible one-ways")
        );
    }

    [Fact]
    public void DetectsCloseVerticesPointsAndNearlySquareBuildings()
    {
        var doc = new Document();
        doc.Merge([
            Node(1, 0, 0),
            Node(2, 10, 0),
            Node(3, 10.7, 10),
            Node(4, 0, 10),
            Road(1, [1, 2, 3, 4, 1], new() { ["building"] = "yes" }),
            Node(5, 30, 30),
            Node(6, 30.1, 30),
            Node(7, 50, 30),
            Road(2, [5, 6, 7]),
            Node(8, 100, 100),
            Node(9, 100.1, 100),
        ]);
        var results = Watch(doc);
        Assert.Single(results.Issues, i => i.Category == "Unsquare buildings");
        Assert.Single(results.Issues, i => i.Category == "Close vertices");
        Assert.Single(results.Issues, i => i.Category == "Close points");
        doc.Commit([
            Node(9, 100.1, 100, new() { ["level"] = "2" }),
            Road(1, [1, 2, 3, 4, 1], new() { ["building"] = "yes", ["nonsquare"] = "yes" }),
        ]);
        Assert.DoesNotContain(results.Issues, i => i.Category is "Close points" or "Unsquare buildings");
    }

    [Fact]
    public void ChecksMetadataWithoutNetworkAccess()
    {
        var items = new[]
        {
            Node(
                1,
                1,
                1,
                new()
                {
                    ["name"] = "House",
                    ["building"] = "house",
                    ["email"] = "bad",
                    ["website"] = "example.org",
                    ["source"] = "Google Maps",
                }
            ),
            Node(2, 10, 10, new() { ["name"] = "Foo" }),
            Node(3, 20, 20, new() { ["highway"] = "stop" }),
        };
        var schema = new OsmValidationPresets([
            ("Stop", new Dictionary<string, string> { { "highway", "stop" } }, ["vertex"]),
        ]);
        var issues = ValidationResults
            .Scan(items, default, ValidationPlugin.Rules(presets: schema))
            .Issues.Select(i => i.Category)
            .ToHashSet();
        Assert.True(
            issues.SetEquals([
                "Private contact data",
                "Suspicious names",
                "Invalid links",
                "Invalid email",
                "Incompatible source",
                "Missing feature type",
                "Mismatched geometry",
            ])
        );
        var shop = Node(
            4,
            0,
            0,
            new()
            {
                ["building"] = "house",
                ["shop"] = "bakery",
                ["email"] = "hello@example.org",
                ["source"] = "Google Books",
            }
        );
        Assert.Empty(ValidationResults.Scan([shop], default, ValidationPlugin.Rules()).Issues);
    }
}

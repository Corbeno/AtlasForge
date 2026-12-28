namespace AtlasForge.Tests;

public class LocalSearchTests
{
    [Fact]
    public async Task KeepSearchingChecksOnlyNewLiveObjectsAndBuffersOverlappingDownloads()
    {
        var doc = new Document();
        doc.Merge([Building]);
        var checkedKeys = new List<Key>();
        var query = new LocalQuery("name~\"^Park\"", false, false, new HashSet<Key>()).Compile();
        var watch = new SearchWatch();
        Assert.False(watch.Running);
        var session = new SearchWatch.Session(doc, "name~\"^Park\"", feature =>
        {
            checkedKeys.Add(feature.Key);
            return query(feature);
        });
        var node = new Feature(Key.N(1), 1, default, [], new() { ["name"] = "Park Road" });
        var other = new Feature(Key.N(2), 1, default, []);
        var next = node with { Key = Key.N(3) };
        // The first download arrives while the initial search is still in progress.
        doc.Merge([node, other, Building, node with { Key = Key.N(4), Action = "delete" }]);
        Assert.False(session.Edited);
        watch.Set(session);
        var first = session.MatchPending();
        doc.Merge([node, next]);
        await first;
        doc.Commit([other with { Tags = node.Tags }]);
        await session.MatchPending();
        Assert.Equal([node.Key, other.Key, next.Key], checkedKeys);
        Assert.Equal([node, next], session.Results);
        watch.Set(null);
        doc.Merge([node with { Key = Key.N(5) }]);
        Assert.Empty(session.Pending);
        Assert.False(watch.Running);
    }

    [Fact]
    public void HistoryRestoresDraftAndMostRecentOptionsAfterRestart()
    {
        var dir = Directory.CreateTempSubdirectory();
        var path = Path.Combine(dir.FullName, "preferences.json");
        try
        {
            var preferences = new PluginPreferences(path);
            var history = LocalSearchHistory.Load(preferences);
            Assert.Empty(history.Recent);
            Assert.Equal(new LocalOptions(), history.Last);
            for (var i = 0; i <= LocalSearchHistory.Limit; i++)
                history.Record(new($"id:{i}"));
            var repeated = new LocalOptions("id:1", true, true, SelectionMode.Add);
            history.Record(repeated);
            history.Last = new("name~\"^Main", false, true, SelectionMode.Keep);
            Assert.Null(preferences.Set(LocalSearchHistory.Key, history));
            var saved = LocalSearchHistory.Load(new PluginPreferences(path));
            Assert.Equal(history.Last, saved.Last);
            Assert.Equal(LocalSearchHistory.Limit, saved.Recent.Count);
            Assert.Equal(repeated, saved.Recent[0]);
            Assert.Equal($"id:{LocalSearchHistory.Limit}", saved.Recent[1].Query);
            Assert.Single(saved.Recent, item => item.Query == repeated.Query);
            Assert.DoesNotContain(saved.Recent, item => item.Query == "id:0");
        }
        finally
        {
            File.Delete(path);
            dir.Delete();
        }
    }

    static readonly Feature Building = new(
        new(Kind.Way, 42),
        3,
        default,
        [1, 2, 3, 1],
        new()
        {
            ["building"] = "yes",
            ["name"] = "Main Hall",
            ["addr:street"] = "Park Road",
            ["height"] = "10.5",
        },
        action: "modify"
    )
    {
        Revision = new("Jane Doe", null, 234),
    };

    [Theory]
    [InlineData("building=yes", true)]
    [InlineData("building=ye", false)]
    [InlineData("building=* -name=*", false)]
    [InlineData("building=* -amenity=*", true)]
    [InlineData("building=yes & name:hall", true)]
    [InlineData("name:-", false)]
    [InlineData("name:\"Main H\"", true)]
    [InlineData("\"addr:street\"=\"Park Road\"", true)]
    [InlineData("addr:street = \"park road\"", true)]
    [InlineData("type:way (building=house OR building=yes) closed", true)]
    [InlineData("type:node | area AND NOT closed", false)]
    [InlineData("type:node OR type:way AND tagged", true)]
    [InlineData("type:node | (area -new) modified", true)]
    [InlineData("id:40-45 nodes:4- version:3 tags:4", true)]
    [InlineData("changeset:234 user:\"Jane Doe\"", true)]
    [InlineData("height>10 height<=10.5", true)]
    [InlineData("height<9", false)]
    [InlineData("name~\"^(Main|Park)\\s\"", true)]
    [InlineData("name!~\"Hall$\"", false)]
    [InlineData("building!=yes", false)]
    [InlineData("*=yes", true)]
    [InlineData("park", true)]
    [InlineData("selected", true)]
    public void Matches(string query, bool expected)
    {
        var test = new LocalQuery(query, false, false, new HashSet<Key> { Building.Key }).Compile();
        Assert.Equal(expected, test(Building));
    }

    [Fact]
    public void SelectionAndMemberFiltersDistinguishKindsWithTheSameId()
    {
        var relation = new Feature(
            new(Kind.Relation, 42),
            1,
            default,
            [],
            members: [new(Building.Key, "outer"), new(Key.N(42), "label")]
        );
        var selected = new HashSet<Key> { Building.Key };
        var test = new LocalQuery(
            "type:relation members:2- role:outer -selected",
            false,
            false,
            selected
        ).Compile();
        Assert.True(test(relation));
        Assert.False(test(Building));
        selected.Add(relation.Key);
        Assert.False(test(relation));
    }

    [Fact]
    public void RegexAndCaseOptionsApplyToKeysAndValues()
    {
        bool Match(string query, bool sensitive, bool regex) =>
            new LocalQuery(query, sensitive, regex, new HashSet<Key>()).Compile()(Building);
        Assert.True(Match("\"^addr:\"=\"road$\"", false, true));
        Assert.False(Match("\"^addr:\"=\"road$\"", true, true));
        Assert.False(Match("Building=yes", true, false));
        Assert.False(Match("name=Main.*", false, false));
    }

    [Theory]
    [InlineData("")]
    [InlineData("building=")]
    [InlineData("name=\"open")]
    [InlineData("(type:node")]
    [InlineData("type:invalid")]
    [InlineData("type:node,way")]
    [InlineData("type:node,relation")]
    [InlineData("type:1")]
    [InlineData("tags:abc")]
    [InlineData("name=* AND")]
    [InlineData("building=yes OR")]
    [InlineData("name~\"[\"")]
    public void RejectsInvalidQueries(string query)
    {
        var error = Record.Exception(() => new LocalQuery(query, false, false, new HashSet<Key>()).Compile());
        Assert.True(error is FormatException or System.Text.RegularExpressions.RegexParseException);
    }

    [Fact]
    public void RefinesSelectionInOrder()
    {
        Key[] old = [Key.N(3), Key.N(1)];
        Key[] found = [Key.N(1), Building.Key];
        Key[] Apply(SelectionMode mode) => LocalSearchDialog.Combine(mode, old, found);
        Assert.Equal(found, Apply(SelectionMode.Replace));
        Assert.Equal([Key.N(3), Key.N(1), Building.Key], Apply(SelectionMode.Add));
        Assert.Equal([Key.N(3)], Apply(SelectionMode.Remove));
        Assert.Equal([Key.N(1)], Apply(SelectionMode.Keep));
    }
}

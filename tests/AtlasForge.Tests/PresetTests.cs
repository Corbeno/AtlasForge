namespace AtlasForge.Tests;

public class PresetTests
{
    static readonly Lazy<PresetCatalog> Catalog = new(() => PresetStore.Bundled);

    [Fact]
    public void RecentPresetsSurviveReloadAndRespectFilters()
    {
        var catalog = Catalog.Value;
        var brand = catalog.Search("point", "Starbucks").First();
        var path = Path.GetTempFileName();
        try
        {
            var ids = PresetHistory.Record([brand.Id, "removed", "amenity/cafe"], "amenity/cafe");
            Assert.Equal(["amenity/cafe", brand.Id, "removed"], ids);
            Assert.Null(new PluginPreferences(path).Set(PresetHistory.Key, ids));
            var recent = new PluginPreferences(path).Get<string[]>(PresetHistory.Key, []);
            var points = catalog.Search("point", "");
            var ordered = PresetHistory.Order(points, recent, catalog, "point", null, brand);
            Assert.Equal("amenity/cafe", ordered[0].Id);
            Assert.Same(brand, ordered[1]);
            Assert.Equal(points.Where(p => p.Id != "amenity/cafe"), ordered.Skip(2));
            var lines = catalog.Search("line", "");
            Assert.Equal(lines, PresetHistory.Order(lines, recent, catalog, "line", null, null));
            var brands = catalog.Search("point", "", BrandIndex.Group);
            var filtered = PresetHistory.Order(brands, recent, catalog, "point", BrandIndex.Group, null);
            Assert.Same(brand, filtered[0]);
            Assert.Equal(brands.Length, filtered.Length);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void BrandSearchKeepsCompactAliasesAndTagOrderBetweenEntries()
    {
        var parent = Catalog.Value.Presets["amenity/cafe"];
        var builder = new BrandBuilder();
        TagPreset Brand(string json)
        {
            using var data = System.Text.Json.JsonDocument.Parse(json);
            return new TagPreset(parent, "amenity", "cafe", data.RootElement, [], builder);
        }
        var first = Brand(
            """
            {"id":"test-1","displayName":"The Shop","matchNames":["Café Bleu","Café Bleu"],
             "tags":{"amenity":"cafe","brand":"The Shop","name:fr":"Le Coin","cuisine":"ice_cream"}}
            """
        );
        var second = Brand(
            """
            {"id":"test-2","displayName":"Bistro","tags":{"amenity":"cafe","brand":"Bistro"}}
            """
        );
        Assert.Equal(78, first.BrandRank("cafebleu", "cafebleu", ["cafebleu"]));
        Assert.Equal(78, first.BrandRank("lecoin", "lecoin", ["lecoin"]));
        Assert.Equal(
            48,
            first.BrandRank("cuisine ice cream", "cuisineicecream", ["cuisine", "ice", "cream"])
        );
        Assert.Equal(-1, second.BrandRank("cafebleu", "cafebleu", ["cafebleu"]));
        Assert.Equal("The Shop", first.Add["brand"]);
        Assert.Equal("Le Coin", first.Remove["name:fr"]);
        Assert.Equal("Bistro", second.Add["brand"]);
        Assert.False(second.Add.ContainsKey("name:fr"));
        Assert.Equal(100, first.BrandRank("the shop", "theshop", ["the", "shop"]));
        Assert.Equal("cafe bleu", SchemaJson.Fold("  Café --- BLEU!"));
        Assert.Equal(new string('a', 600), SchemaJson.Fold(new string('A', 600)));
    }

    [Fact]
    public void SearchFiltersByGeometryAndRecognizesAliases()
    {
        var catalog = Catalog.Value;
        Assert.Equal("amenity/cafe", catalog.Search("point", "café").First().Id);
        Assert.Contains(catalog.Search("point", "espresso"), p => p.Id == "amenity/cafe");
        Assert.DoesNotContain(catalog.Search("line", "Starbucks"), p => p.Name == "Starbucks");
    }

    [Fact]
    public void BrandReplacementRetainsBranchSpecificTags()
    {
        var catalog = Catalog.Value;
        var old = catalog.Search("point", "Starbucks").First();
        var next = catalog.Search("point", "mcdonalds").First();
        var original = new Feature(Key.N(1), 1, default, [], new(old.Add) { ["addr:street"] = "Main" });
        var tags = catalog.Change(original, "point", old, next);
        Assert.Equal("Main", tags["addr:street"]);
        Assert.Equal("Q38076", tags["brand:wikidata"]);
        Assert.Equal("fast_food", tags["amenity"]);
        Assert.Equal("Q37158", original.Tags["brand:wikidata"]);
    }

    [Fact]
    public void BrandCategoryPreservesLocalNamesWhenApplyingSuggestions()
    {
        var catalog = Catalog.Value;
        var park = Assert.Single(catalog.Brands.All, p =>
            p.Id == "brands/tourism/theme_park/legoland-744610"
        );
        var feature = new Feature(Key.N(1), 1, default, [], new() { ["name"] = "LEGOLAND California" });
        var tags = catalog.Change(feature, "point", null, park);
        Assert.Equal("LEGOLAND California", tags["name"]);
        Assert.Equal("LEGOLAND", tags["brand"]);

        var union = Assert.Single(catalog.Brands.All, p => p.Id == "brands/office/union/cfdt-98227a");
        Assert.True(union.Protected("name:fr"));
        Assert.True(union.Protected("official_name"));
        Assert.True(union.Protected("short_name"));
        Assert.False(union.Protected("old_name"));
    }

    [Fact]
    public void NameAloneDoesNotAssignBrandIdentity()
    {
        var match = Catalog.Value.Match(
            "point",
            new Dictionary<string, string>() { ["name"] = "Starbucks", ["amenity"] = "cafe" }
        );
        Assert.Equal("amenity/cafe", match?.Id);
    }
}

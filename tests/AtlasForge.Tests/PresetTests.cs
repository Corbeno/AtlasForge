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
    public void NameAloneDoesNotAssignBrandIdentity()
    {
        var match = Catalog.Value.Match(
            "point",
            new Dictionary<string, string>() { ["name"] = "Starbucks", ["amenity"] = "cafe" }
        );
        Assert.Equal("amenity/cafe", match?.Id);
    }
}

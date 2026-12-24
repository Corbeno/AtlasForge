namespace AtlasForge;

// Isolate the optional assembly so Validation can load without Presets installed.
internal sealed class ValidationCatalog
{
    PresetCatalog? previous;
    OsmValidationPresets? checks;

    public OsmValidationPresets? Capture(Editor e)
    {
        var catalog = e.GetService<IPresetSource>()?.Catalog;
        if (catalog != previous)
        {
            checks =
                catalog == null
                    ? null
                    : new OsmValidationPresets(
                        catalog
                            .Presets.Values.Where(p => p.Searchable)
                            .Select(p => (p.Name, (IReadOnlyDictionary<string, string>)p.Match, p.Geometry))
                    );
            previous = catalog;
        }
        return checks;
    }
}

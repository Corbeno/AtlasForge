namespace AtlasForge;

internal static class PresetHistory
{
    public const string Key = "presets.recent";

    public static string[] Record(string[] recent, string id) =>
        recent.Prepend(id).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct().ToArray();

    public static TagPreset[] Order(
        TagPreset[] results,
        string[] recent,
        PresetCatalog catalog,
        string geometry,
        string? category,
        TagPreset? previous
    )
    {
        var ids = recent.ToHashSet();
        var matches = results.Where(p => ids.Contains(p.Id)).ToDictionary(p => p.Id);
        if (category == null)
        {
            if (previous is { Searchable: false } or { Parent: not null })
                matches[previous.Id] = previous;
            if (recent.Any(id => id?.StartsWith("brands/", StringComparison.Ordinal) == true))
                foreach (var brand in catalog.Brands.For(geometry))
                    if (ids.Contains(brand.Id))
                        matches[brand.Id] = brand;
        }
        var ordered = new List<TagPreset>();
        foreach (var id in recent)
            if (id != null && matches.Remove(id, out var preset))
                ordered.Add(preset);
        ordered.AddRange(matches.Values);
        ordered.AddRange(results.Where(p => !ids.Contains(p.Id)));
        return ordered.ToArray();
    }
}

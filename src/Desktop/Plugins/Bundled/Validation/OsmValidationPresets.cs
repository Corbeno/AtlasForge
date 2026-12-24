namespace AtlasForge;

/// <summary>Read-only index of exact iD preset tags for geometry and generic name checks.</summary>
internal sealed class OsmValidationPresets
{
    readonly Dictionary<(string Key, string Value), List<(string Name, string[] Geometry)>> index = [];

    /// <summary>Index unambiguous presets. Call again with a new catalog after a schema update.</summary>
    /// <param name="presets">English names, identifying tags and allowed geometry types.</param>
    public OsmValidationPresets(
        IEnumerable<(string Name, IReadOnlyDictionary<string, string> Tags, string[] Geometry)> presets
    )
    {
        foreach (var (name, tags, geometry) in presets)
        {
            if (tags.Count != 1 || geometry.Length == 0)
                continue;
            var pair = tags.First();
            if (pair.Value == "*" || pair.Key is "building" or "building:part" or "area")
                continue;
            if (!index.TryGetValue((pair.Key, pair.Value), out var matches))
                index.Add((pair.Key, pair.Value), matches = []);
            matches.Add((name, [.. geometry]));
        }
    }

    /// <summary>Check a feature against exact presets. Pass the current document geometry.</summary>
    public IEnumerable<OsmIssue> Validate(Feature feature, string geometry)
    {
        if (geometry == "relation" || feature.Tags.Count == 0 || feature.Get("addr:interpolation") != "")
            yield break;
        var name = feature.Get("name");
        foreach (var (key, value) in feature.Tags)
        {
            if (!index.TryGetValue((key, value), out var matches))
                continue;
            if (
                name != ""
                && feature.Get("wikidata") == ""
                && feature.Get("brand:wikidata") == ""
                && feature.Get("operator:wikidata") == ""
                && matches.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            )
                yield return new(
                    feature.Key,
                    "Suspicious names",
                    "Check whether name is a real name or just the type of feature.",
                    false
                );
            if (
                key
                is not (
                    "highway"
                    or "railway"
                    or "waterway"
                    or "aeroway"
                    or "natural"
                    or "landuse"
                    or "amenity"
                    or "leisure"
                    or "shop"
                    or "tourism"
                    or "entrance"
                    or "barrier"
                    or "power"
                    or "man_made"
                )
            )
                continue;
            if (
                matches.Any(m => m.Geometry.Contains(geometry))
                || geometry == "area" && feature.Get("area") == "yes"
            )
                continue;
            var allowed = matches
                .SelectMany(m => m.Geometry)
                .Where(g => g != "relation")
                .Distinct()
                .ToArray();
            if (allowed.Length == 0)
                continue;
            yield return new(
                feature.Key,
                "Mismatched geometry",
                $"Check {key}={value}. Current geometry: {geometry}. Expected: {string.Join(" or ", allowed)}.",
                false
            );
        }
    }
}

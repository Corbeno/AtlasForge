using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtlasForge;

/// <summary>A selectable feature classification or brand suggestion.</summary>
public sealed partial class TagPreset
{
    /// <summary>Base classification of this brand.</summary>
    public readonly TagPreset? Parent;

    /// <summary>Classification associated with a brand.</summary>
    public readonly string? BrandType;

    /// <summary>Whether this brand is derived from a template.</summary>
    public readonly bool FromTemplate;

    /// <summary>Keys retained when switching types.</summary>
    public readonly string[] Preserve = [];
    readonly Regex[] protectedKeys = [];
    readonly string[] include = [];
    readonly string[] exclude = [];
    readonly string compact = "";
    readonly string brandKey = "";
    readonly string englishKey = "";

    static string[] Locations(JsonElement set, string name) =>
        set.Prop(name) is { ValueKind: JsonValueKind.Array } values
            ? values
                .EnumerateArray()
                .Select(x =>
                    x.ValueKind == JsonValueKind.String
                        ? x.GetString()!.Replace(".geojson", "").ToUpperInvariant()
                        : x.GetRawText()
                )
                .ToArray()
            : [];

    /// <summary>A selectable feature classification or brand suggestion.</summary>
    public TagPreset(TagPreset parent, string key, string value, JsonElement item)
        : this(parent, key, value, item, [], []) { }

    internal TagPreset(
        TagPreset parent,
        string key,
        string value,
        JsonElement item,
        string[] defaults,
        Dictionary<string, Regex> patterns
    )
    {
        Parent = parent;
        FromTemplate = item.Prop("fromTemplate").ValueKind == JsonValueKind.True;
        Id = "brands/" + key + "/" + value + "/" + item.Str("id");
        Name = item.Str("displayName");
        Geometry = parent.Id == key ? ["point", "area"] : parent.Geometry;
        Fields = parent.Fields;
        More = parent.More;
        Searchable = true;
        var tags = item.TagSet("tags");
        if (
            Name.Length == 0
            || item.Str("id").Length == 0
            || tags.GetValueOrDefault(key) != value
            || tags.Any(t =>
                string.IsNullOrWhiteSpace(t.Key) || string.IsNullOrWhiteSpace(t.Value) || t.Value == "*"
            )
        )
            throw new InvalidDataException("Invalid brand " + Id);
        Match = new() { [key] = value };
        Add = new(parent.Add);
        foreach (var (k, v) in tags)
            Add[k] = v;
        Remove = Add;
        Preserve = item.TryGetProperty("preserveTags", out _) ? item.Strings("preserveTags") : defaults;
        protectedKeys = new Regex[Preserve.Length];
        for (int i = 0; i < Preserve.Length; i++)
        {
            var pattern = Preserve[i];
            if (!patterns.TryGetValue(pattern, out var regex))
                patterns[pattern] = regex = new Regex(pattern, RegexOptions.NonBacktracking);
            protectedKeys[i] = regex;
        }
        var set = item.Prop("locationSet");
        include = Locations(set, "include");
        exclude = Locations(set, "exclude");
        var global = include.Contains("001") || include.Length == 0;
        var scope = global ? "Worldwide" : string.Join(", ", include);
        Region = scope + (exclude.Length == 0 ? "" : " except " + string.Join(", ", exclude));
        BrandType = parent.Id == key ? value.Replace('_', ' ') : parent.Name;
        Summary = BrandType + "   ·   " + (global && exclude.Length > 0 ? "Multiple regions" : scope);

        nameKey = SchemaJson.Fold(Name);
        compact = nameKey.Replace(" ", "");
        brandKey = SchemaJson.Fold(item.Prop("tags").Str("brand")).Replace(" ", "");
        englishKey = SchemaJson.Fold(item.Prop("tags").Str("brand:en")).Replace(" ", "");
        var names = item.Strings("matchNames")
            .Concat(
                tags.Where(t => t.Key.Contains("name") || t.Key.StartsWith("brand", StringComparison.Ordinal))
                    .Select(t => t.Value)
            )
            .Distinct()
            .Select(SchemaJson.Fold);
        aliases = string.Join(" ", names.Select(n => n.Contains(' ') ? n + " " + n.Replace(" ", "") : n));
        tagKey = SchemaJson.Fold(
            key
                + " "
                + value
                + " "
                + BrandType
                + " "
                + string.Join(" ", tags.Select(t => t.Key + " " + t.Value))
        );
        idKey = SchemaJson.Fold(item.Str("id"));
        terms = "";
    }

    /// <summary>Check whether to preserve a key.</summary>
    public bool Protected(string key) => protectedKeys.Any(pattern => pattern.IsMatch(key));

    /// <summary>Rank this brand for a country code.</summary>
    public int RegionRank(string? country)
    {
        if (string.IsNullOrEmpty(country))
            return 0;
        if (exclude.Contains(country))
            return -1;
        if (include.Contains(country))
            return 1;
        return include.Contains("001") ? 0 : -1;
    }

    /// <summary>Rank a brand against the normalized query.</summary>
    public int BrandRank(string q, string joined, string[] parts)
    {
        if (nameKey == q || compact == joined)
            return 100;
        if (brandKey == joined || englishKey == joined)
            return 96;
        if (
            nameKey.StartsWith(q, StringComparison.Ordinal)
            || compact.StartsWith(joined, StringComparison.Ordinal)
        )
            return 89;
        if (nameKey.Contains(q) || compact.Contains(joined))
            return 83;
        if (aliases.Contains(q) || aliases.Contains(joined) || idKey == q)
            return 78;
        if (tagKey.Contains(q))
            return 48;
        foreach (var word in parts)
            if (!nameKey.Contains(word) && !aliases.Contains(word) && !tagKey.Contains(word))
                return -1;
        return 45;
    }
}

/// <summary>Lookup table for regional brand presets.</summary>
public sealed class BrandIndex
{
    /// <summary>Category ID for brand suggestions.</summary>
    public const string Group = "nsi:brands";

    /// <summary>Version of the loaded data.</summary>
    public readonly Version Version;

    /// <summary>All loaded brand suggestions.</summary>
    public readonly TagPreset[] All;
    readonly Dictionary<string, List<TagPreset>> identities = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, TagPreset[]> byGeometry = new();

    /// <summary>Lookup table for regional brand presets.</summary>
    public BrandIndex(PresetCatalog catalog, Version version, JsonElement data)
    {
        Version = version;
        var entries = new List<TagPreset>();
        var ids = new HashSet<string>();
        var patterns = new Dictionary<string, Regex>();
        if (data.Prop("_meta").Str("version") != version.ToString())
            throw new InvalidDataException("Wrong brand release.");
        foreach (var category in data.GetProperty("nsi").EnumerateObject())
        {
            if (!category.Name.StartsWith("brands/", StringComparison.Ordinal))
                continue;
            var path = category.Name[7..];
            var parts = path.Split('/');
            var parent = catalog.Presets.GetValueOrDefault(path)
                ?? catalog.Presets.GetValueOrDefault(parts[0])
                ?? throw new InvalidDataException("Unknown brand category " + path);
            var defaults = category.Value.Prop("properties").Strings("preserveTags");
            foreach (var item in category.Value.GetProperty("items").EnumerateArray())
            {
                var brand = new TagPreset(parent, parts[0], parts[1], item, defaults, patterns);
                if (!ids.Add(brand.Id))
                    throw new InvalidDataException("Repeated brand ID.");
                entries.Add(brand);
                foreach (var key in new[] { "brand:wikidata", "brand" })
                {
                    if (!brand.Add.TryGetValue(key, out var identity))
                        continue;
                    if (!identities.TryGetValue(identity, out var matches))
                        identities[identity] = matches = [];
                    matches.Add(brand);
                }
            }
        }
        if (entries.Count < 10000 || !identities.ContainsKey("Q37158"))
            throw new InvalidDataException("Incomplete Name Suggestion Index.");
        All = entries
            .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.FromTemplate)
            .ToArray();
        foreach (var g in catalog.Defaults.Keys)
            byGeometry[g] = All.Where(p => p.Geometry.Contains(g)).ToArray();
    }

    /// <summary>Return entries for a geometry.</summary>
    public TagPreset[] For(string geometry) => byGeometry[geometry];

    // Never infer a chain from a business name alone. Class and identity must both agree.
    /// <summary>Find the closest preset for a geometry and tag set.</summary>
    public TagPreset? Match(string geometry, IReadOnlyDictionary<string, string> tags)
    {
        var identity = tags.GetValueOrDefault("brand:wikidata") ?? tags.GetValueOrDefault("brand");
        if (identity == null || !identities.TryGetValue(identity, out var candidates))
            return null;
        var country = tags.GetValueOrDefault("addr:country")?.ToUpperInvariant();
        TagPreset? best = null;
        int score = int.MinValue;
        foreach (var p in candidates)
        {
            if (!p.Geometry.Contains(geometry) || p.Match.Any(t => tags.GetValueOrDefault(t.Key) != t.Value))
                continue;
            int n = p.Add.Count(t => tags.GetValueOrDefault(t.Key) == t.Value) * 4 + p.RegionRank(country);
            if (n > score || n == score && p.Name.Length < best!.Name.Length)
            {
                score = n;
                best = p;
            }
        }
        return best;
    }
}

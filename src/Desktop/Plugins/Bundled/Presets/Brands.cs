using System.Text;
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

    static string[] Locations(JsonElement set, string name)
    {
        if (set.Prop(name) is not { ValueKind: JsonValueKind.Array } values)
            return [];
        var result = new string[values.GetArrayLength()];
        int i = 0;
        foreach (var x in values.EnumerateArray())
            result[i++] =
                x.ValueKind == JsonValueKind.String
                    ? x.GetString()!.Replace(".geojson", "").ToUpperInvariant()
                    : x.GetRawText();
        return result;
    }

    /// <summary>A selectable feature classification or brand suggestion.</summary>
    public TagPreset(TagPreset parent, string key, string value, JsonElement item)
        : this(parent, key, value, item, [], new BrandBuilder()) { }

    internal TagPreset(
        TagPreset parent,
        string key,
        string value,
        JsonElement item,
        string[] defaults,
        BrandBuilder builder
    )
    {
        Parent = parent;
        FromTemplate = item.Prop("fromTemplate").ValueKind == JsonValueKind.True;
        var id = item.Str("id");
        Id = $"brands/{key}/{value}/{id}";
        Name = item.Str("displayName");
        Geometry = parent.Id == key ? ["point", "area"] : parent.Geometry;
        Fields = parent.Fields;
        More = parent.More;
        Searchable = true;
        var tags = item.TagSet("tags");
        if (
            Name.Length == 0
            || id.Length == 0
            || tags.GetValueOrDefault(key) != value
            || tags.Any(t =>
                string.IsNullOrWhiteSpace(t.Key) || string.IsNullOrWhiteSpace(t.Value) || t.Value == "*"
            )
        )
            throw new InvalidDataException("Invalid brand " + Id);
        Match = new() { [key] = value };
        Add = new(parent.Add);
        Add.EnsureCapacity(tags.Count);
        foreach (var (k, v) in tags)
            Add[k] = v;
        Remove = Add;
        Preserve = item.TryGetProperty("preserveTags", out _) ? item.Strings("preserveTags") : defaults;
        protectedKeys = builder.PreservePatterns(Preserve);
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
        brandKey = SchemaJson.Fold(tags.GetValueOrDefault("brand", "")).Replace(" ", "");
        englishKey = SchemaJson.Fold(tags.GetValueOrDefault("brand:en", "")).Replace(" ", "");
        aliases = builder.Aliases(item, tags);
        tagKey = builder.TagKey(key, value, BrandType, tags);
        idKey = SchemaJson.Fold(id);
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

// Each catalog build reuses search buffers and shares compiled patterns across presets.
internal sealed class BrandBuilder
{
    readonly Dictionary<string, Regex> patterns = new();
    readonly HashSet<string> seen = new();
    readonly StringBuilder text = new();

    internal Regex[] PreservePatterns(string[] keys)
    {
        if (keys.Length == 0)
            return [];
        var result = new Regex[keys.Length];
        for (int i = 0; i < keys.Length; i++)
        {
            var pattern = keys[i];
            if (!patterns.TryGetValue(pattern, out var regex))
                patterns[pattern] = regex = new Regex(pattern, RegexOptions.NonBacktracking);
            result[i] = regex;
        }
        return result;
    }

    internal string Aliases(JsonElement item, Dictionary<string, string> tags)
    {
        seen.Clear();
        text.Clear();
        if (item.Prop("matchNames") is { ValueKind: JsonValueKind.Array } names)
            foreach (var name in names.EnumerateArray())
                AppendAlias(name.GetString()!);
        foreach (var (key, value) in tags)
            if (key.Contains("name") || key.StartsWith("brand", StringComparison.Ordinal))
                AppendAlias(value);
        return text.ToString();
    }

    void AppendAlias(string name)
    {
        if (!seen.Add(name))
            return;
        if (seen.Count > 1)
            text.Append(' ');
        var folded = SchemaJson.Fold(name);
        text.Append(folded);
        if (folded.Contains(' '))
            text.Append(' ').Append(folded.Replace(" ", ""));
    }

    internal string TagKey(string key, string value, string type, Dictionary<string, string> tags)
    {
        text.Clear().Append(key).Append(' ').Append(value).Append(' ').Append(type);
        foreach (var pair in tags)
            text.Append(' ').Append(pair.Key).Append(' ').Append(pair.Value);
        return SchemaJson.Fold(text.ToString());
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
        var builder = new BrandBuilder();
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
                var brand = new TagPreset(parent, parts[0], parts[1], item, defaults, builder);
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

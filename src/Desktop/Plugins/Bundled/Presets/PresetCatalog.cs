using System.Globalization;
using System.Text;
using System.Text.Json;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

/// <summary>Readers for optional fields in preset data.</summary>
public static class SchemaJson
{
    /// <summary>Read a property or return an undefined element.</summary>
    public static JsonElement Prop(this JsonElement x, string name) =>
        x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var v) ? v : default;

    /// <summary>Read a string or return the fallback.</summary>
    public static string Str(this JsonElement x, string name, string fallback = "") =>
        x.Prop(name) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : fallback;

    /// <summary>Read an array of strings.</summary>
    public static string[] Strings(this JsonElement x, string name)
    {
        if (x.Prop(name) is not { ValueKind: JsonValueKind.Array } values)
            return [];
        var result = new string[values.GetArrayLength()];
        int i = 0;
        foreach (var value in values.EnumerateArray())
            result[i++] = value.GetString()!;
        return result;
    }

    /// <summary>Read an object of OSM key-value pairs.</summary>
    public static Tags TagSet(this JsonElement x, string name)
    {
        var values = x.GetProperty(name);
        var tags = new Tags(values.GetPropertyCount());
        foreach (var entry in values.EnumerateObject())
            tags.Add(entry.Name, entry.Value.GetString()!);
        return tags;
    }

    /// <summary>Geographic applicability from the schema.</summary>
    public static string Region(this JsonElement x)
    {
        var region = x.Prop("locationSet");
        var include = region.Strings("include").Where(s => s != "Planet").ToArray();
        var exclude = region.Strings("exclude");
        string Codes(string[] a) =>
            string.Join(", ", a.Select(s => s == "Q46" ? "Europe" : s.ToUpperInvariant()));
        return include.Length > 0 ? "For " + Codes(include)
            : exclude.Length > 0 ? "Outside " + Codes(exclude)
            : "";
    }

    /// <summary>Normalize text for search.</summary>
    public static string Fold(string s)
    {
        var normalized = s.Normalize(NormalizationForm.FormD);
        Span<char> buffer =
            normalized.Length <= 512 ? stackalloc char[normalized.Length] : new char[normalized.Length];
        int length = 0;
        foreach (char c in normalized)
            if (char.IsLetterOrDigit(c))
                buffer[length++] = char.ToLowerInvariant(c);
            else if (
                CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark
                && length > 0
                && buffer[length - 1] != ' '
            )
                buffer[length++] = ' ';
        var result = buffer[..length].TrimEnd(' ');
        return result.SequenceEqual(s) ? s : new string(result);
    }
}

/// <summary>Schema definition for a single tag editor field.</summary>
public sealed class PresetField(string id, JsonElement raw, JsonElement lang)
{
    /// <summary>Stable schema identifier.</summary>
    public readonly string Id = id;

    /// <summary>OSM tag key.</summary>
    public readonly string Key = raw.Str("key");

    /// <summary>Display text for the field.</summary>
    public readonly string Label = lang.Str("label", id);

    /// <summary>Widget type requested by the schema.</summary>
    public readonly string Type = raw.Str("type");

    /// <summary>Initial value suggested by the schema.</summary>
    public readonly string Default = raw.Str("default");

    /// <summary>Placeholder text for the input.</summary>
    public readonly string Hint = lang.Str("placeholder");

    /// <summary>Geographic applicability from the schema.</summary>
    public readonly string Region = raw.Region();

    /// <summary>Individual keys of a multi-key field.</summary>
    public readonly string[] Keys = raw.Strings("keys");

    /// <summary>Values offered by the picker.</summary>
    public readonly string[] Options = raw.Strings("options");

    /// <summary>Supported OSM geometry types.</summary>
    public readonly string[] Geometry = raw.Strings("geometry");

    /// <summary>Check whether this field applies to a geometry.</summary>
    public bool Supports(string g) => Geometry.Length == 0 || Geometry.Contains(g);

    /// <summary>Get the display name for an option value.</summary>
    public string OptionName(string key)
    {
        var options = lang.Prop("options");
        return options.Str(key, options.Prop(key).Str("title", key.Replace('_', ' ')));
    }

    /// <summary>Get the display name for a subfield.</summary>
    public string SubLabel(string k)
    {
        var part = k.Replace("addr:", "");
        return lang.Prop("types")
            .Str(k, lang.Prop("labels").Str(part, lang.Prop("placeholders").Str(part, OptionName(part))));
    }

    /// <summary>Check prerequisite tags for this field.</summary>
    public bool Eligible(IReadOnlyDictionary<string, string> tags)
    {
        var req = raw.Prop("prerequisiteTag");
        if (req.Str("keyNot") is { Length: > 0 } absent)
            return !tags.ContainsKey(absent);
        if (req.Str("key") is not { Length: > 0 } k)
            return true;
        if (!tags.TryGetValue(k, out var value))
            return false;
        return req.Str("value", value) == value
            && req.Str("valueNot") != value
            && !req.Strings("valuesNot").Contains(value)
            && (req.Strings("values") is not { Length: > 0 } list || list.Contains(value));
    }
}

public sealed partial class TagPreset
{
    /// <summary>Stable schema identifier.</summary>
    public readonly string Id;

    /// <summary>Display name.</summary>
    public readonly string Name;

    /// <summary>Short description for the picker.</summary>
    public readonly string Summary;

    /// <summary>Geographic applicability from the schema.</summary>
    public readonly string Region;

    /// <summary>Supported OSM geometry types.</summary>
    public readonly string[] Geometry;

    /// <summary>Fields used by the preset.</summary>
    public readonly string[] Fields;

    /// <summary>Optional field IDs.</summary>
    public readonly string[] More;

    /// <summary>Whether to include this type in search.</summary>
    public readonly bool Searchable;

    /// <summary>Tags that identify this feature type.</summary>
    public readonly Tags Match;

    /// <summary>Tags suggested when applying the preset.</summary>
    public readonly Tags Add;

    /// <summary>Tags to remove when leaving this type.</summary>
    public readonly Tags Remove;
    readonly double weight;
    readonly string nameKey;
    readonly string tagKey;
    readonly string aliases;
    readonly string terms;
    readonly string idKey;

    /// <summary>A selectable feature classification or brand suggestion.</summary>
    public TagPreset(string id, JsonElement raw, JsonElement lang)
    {
        Id = id;
        Name = lang.Str("name", id);
        Geometry = raw.Strings("geometry");
        Region = raw.Region();
        Searchable = raw.Prop("searchable").ValueKind != JsonValueKind.False;
        Fields = raw.Strings("fields");
        More = raw.Strings("moreFields");
        Match = raw.TagSet("tags");
        Add = raw.TryGetProperty("addTags", out _) ? raw.TagSet("addTags") : Match;
        Remove = raw.TryGetProperty("removeTags", out _) ? raw.TagSet("removeTags") : Add;
        weight = raw.TryGetProperty("matchScore", out var n) ? n.GetDouble() : 1;
        Summary =
            Add.Count == 0
                ? id
                : string.Join("  ·  ", Add.Select(t => t.Key + "=" + (t.Value == "*" ? "yes" : t.Value)));
        nameKey = SchemaJson.Fold(Name);
        tagKey = SchemaJson.Fold(id + " " + Summary);
        idKey = SchemaJson.Fold(id);
        aliases = SchemaJson.Fold(string.Join(" ", lang.Strings("aliases")));
        terms = SchemaJson.Fold(string.Join(" ", lang.Strings("terms")));
    }

    /// <summary>Rank a preset against the normalized query.</summary>
    public int Rank(string q, string[] parts)
    {
        if (q.Length == 0)
            return 0;
        if (nameKey == q)
            return 100;
        if (aliases == q || idKey == q)
            return 95;
        if (nameKey.StartsWith(q, StringComparison.Ordinal))
            return 90;
        if (nameKey.Contains(q, StringComparison.Ordinal))
            return 85;
        if (aliases.Contains(q, StringComparison.Ordinal))
            return 80;
        if (tagKey.Contains(q, StringComparison.Ordinal))
            return 75;
        if (terms.Contains(q, StringComparison.Ordinal))
            return 60;
        foreach (var word in parts)
            if (
                !nameKey.Contains(word)
                && !tagKey.Contains(word)
                && !aliases.Contains(word)
                && !terms.Contains(word)
            )
                return -1;
        return 50;
    }

    /// <summary>Measure how well the given tags match.</summary>
    public double Score(IReadOnlyDictionary<string, string> tags)
    {
        double score = 0;
        foreach (var (k, v) in Match)
        {
            if (
                k.EndsWith(":*", StringComparison.Ordinal)
                && tags.Keys.Any(t => t.StartsWith(k[..^1], StringComparison.Ordinal))
            )
                score += 0.5;
            else if (!tags.TryGetValue(k, out var actual))
                return -1;
            else if (actual == v)
                score++;
            else if (v == "*")
                score += 0.5;
            else
                return -1;
        }
        if (Add != Match)
            foreach (var (k, v) in Add)
                if (!Match.ContainsKey(k) && tags.GetValueOrDefault(k) == v)
                    score++;
        return score * weight * (Searchable ? 1 : 0.999);
    }

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>Search and apply OSM feature types from a loaded schema.</summary>
public sealed class PresetCatalog
{
    /// <summary>Brand suggestions associated with this schema.</summary>
    public BrandIndex Brands { get; set; } = null!;

    /// <summary>Version of the loaded data.</summary>
    public readonly Version Version;

    /// <summary>Preset definitions by ID.</summary>
    public readonly Dictionary<string, TagPreset> Presets = new();

    /// <summary>Field definitions by ID.</summary>
    public readonly Dictionary<string, PresetField> Fields = new();

    /// <summary>Default preset IDs by geometry.</summary>
    public readonly Dictionary<string, string[]> Defaults = new();

    /// <summary>Category titles and member preset IDs.</summary>
    public readonly Dictionary<string, (string Name, string[] Members)> Categories = new();
    readonly Dictionary<string, TagPreset[]> types = new();

    /// <summary>Search and apply OSM feature types from a loaded schema.</summary>
    public PresetCatalog(
        Version version,
        JsonElement presets,
        JsonElement fields,
        JsonElement categories,
        JsonElement defaults,
        JsonElement lang
    )
    {
        Version = version;
        var names = lang.GetProperty("presets").EnumerateObject().ToDictionary(e => e.Name, e => e.Value);
        var labels = lang.GetProperty("fields").EnumerateObject().ToDictionary(e => e.Name, e => e.Value);
        foreach (var e in fields.EnumerateObject())
            Fields.Add(e.Name, new(e.Name, e.Value, labels.GetValueOrDefault(e.Name)));
        foreach (var entry in presets.EnumerateObject())
        {
            var id = entry.Name;
            var raw = entry.Value;
            if (id.StartsWith('@'))
                continue;
            var p = new TagPreset(id, raw, names[id]);
            if (
                p.Geometry.Length == 0
                || p.Fields.Concat(p.More).Any(f => !Fields.ContainsKey(f))
                || p.Add.Any(t =>
                    string.IsNullOrWhiteSpace(t.Key)
                    || t.Key.Contains('*')
                    || string.IsNullOrWhiteSpace(t.Value)
                )
            )
                throw new InvalidDataException("Invalid preset " + id);
            Presets.Add(id, p);
        }
        foreach (var e in categories.EnumerateObject())
            Categories.Add(
                e.Name,
                (lang.Prop("categories").Prop(e.Name).Str("name", e.Name), e.Value.Strings("members"))
            );
        foreach (string g in new[] { "point", "vertex", "line", "area", "relation" })
        {
            Defaults[g] = defaults.Strings(g);
            types[g] = Presets
                .Values.Where(p => p.Geometry.Contains(g))
                .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.Id, StringComparer.Ordinal)
                .ToArray();
            if (Defaults[g].Length == 0 || !types[g].Any(p => p.Searchable))
                throw new InvalidDataException("Missing preset geometry " + g);
        }
        if (
            Presets.Count < 1000
            || Fields.Count < 400
            || Categories.Count == 0
            || Presets.GetValueOrDefault("amenity/cafe")?.Add.GetValueOrDefault("amenity") != "cafe"
        )
            throw new InvalidDataException("Incomplete preset data.");
    }

    /// <summary>Classify a feature for preset matching.</summary>
    public static string Geometry(Document doc, Feature f) => doc.Geometry(f);

    /// <summary>Find the closest preset for a geometry and tag set.</summary>
    public TagPreset? Match(string geometry, IReadOnlyDictionary<string, string> tags)
    {
        if (Brands.Match(geometry, tags) is { } brand)
            return brand;
        TagPreset? best = null;
        double score = 0;
        foreach (var p in types[geometry])
        {
            var n = p.Score(tags);
            if (n > score)
            {
                best = p;
                score = n;
            }
        }
        return best;
    }

    /// <summary>Rank presets matching a search string and filters.</summary>
    public TagPreset[] Search(
        string geometry,
        string query,
        string? category = null,
        string? country = null,
        TagPreset? existing = null
    )
    {
        var normalized = SchemaJson.Fold(query);
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool brandsOnly = category == BrandIndex.Group;
        var order = category == null || brandsOnly ? Defaults[geometry] : Categories[category].Members;
        var options = types[geometry].Where(p => p.Searchable && (category == null || order.Contains(p.Id)));
        if (words.Length == 0)
        {
            if (brandsOnly)
                return Brands.For(geometry);
            return options
                .OrderBy(p =>
                {
                    int i = Array.IndexOf(order, p.Id);
                    return i >= 0 ? i : int.MaxValue;
                })
                .ToArray();
        }
        var matches = new List<(TagPreset p, int rank)>();
        if (!brandsOnly)
            foreach (var p in options)
            {
                int rank = p.Rank(normalized, words);
                if (rank >= 0)
                    matches.Add((p, rank));
            }
        string joined = normalized.Replace(" ", "");
        country = country?.ToUpperInvariant();
        foreach (var p in Brands.For(geometry))
        {
            int rank = p.BrandRank(normalized, joined, words);
            if (rank < 0 || !brandsOnly && category != null && !order.Contains(p.Parent!.Id))
                continue;
            if (p.Parent == (existing?.Parent ?? existing))
                rank += 4;
            else if (p.FromTemplate)
                rank -= 2;
            matches.Add((p, rank + p.RegionRank(country) * 15));
        }
        return matches.OrderByDescending(m => m.rank).ThenBy(m => m.p.Name.Length).Select(m => m.p).ToArray();
    }

    /// <summary>Build a new tag draft by switching presets.</summary>
    public Tags Change(
        Feature feature,
        string geometry,
        TagPreset? previous,
        TagPreset next,
        Document? document = null
    )
    {
        if (!next.Geometry.Contains(geometry))
            throw new ArgumentException("Incompatible geometry.");
        Tags result = new(feature.Tags);
        if (previous == next)
        {
            if (next.Parent != null)
                foreach (var (k, v) in next.Add)
                    if (v != "*")
                        result.TryAdd(k, v);
            return result;
        }
        if (previous != null)
            RemoveOldTags(result, previous, next, geometry);
        if (BrandChanged(feature, previous, next))
        {
            result.Remove("brand:wikidata");
            result.Remove("brand:wikipedia");
        }
        ApplyNewTags(result, next, geometry);
        PreserveGeometry(result, feature, geometry, next, document);
        return result;
    }

    void RemoveOldTags(Tags result, TagPreset previous, TagPreset next, string geometry)
    {
        foreach (var (k, v) in previous.Remove)
        {
            if (previous.Protected(k) && !next.Add.ContainsKey(k))
                continue;
            if (v == "*" || result.GetValueOrDefault(k) == v)
                result.Remove(k);
        }
        foreach (var field in previous.Fields.Select(id => Fields[id]))
            if (
                field.Default != ""
                && field.Supports(geometry)
                && result.GetValueOrDefault(field.Key) == field.Default
            )
                result.Remove(field.Key);
    }

    static bool BrandChanged(Feature feature, TagPreset? previous, TagPreset next)
    {
        // A manual or legacy identity may not be in the old preset's removal list.
        if (next.Parent == null && previous?.Parent == null)
            return false;
        bool Changed(string key) =>
            feature.Tags.TryGetValue(key, out var old) && old != next.Add.GetValueOrDefault(key);
        return Changed("brand") || Changed("brand:wikidata");
    }

    void ApplyNewTags(Tags result, TagPreset next, string geometry)
    {
        foreach (var (k, v) in next.Add)
        {
            if (next.Protected(k) && result.ContainsKey(k))
                continue;
            if (v != "*")
                result[k] = v;
            else if (next.Match.ContainsKey(k) || !result.ContainsKey(k))
                result[k] = "yes";
        }
        foreach (var field in next.Fields.Select(id => Fields[id]))
            if (field.Default != "" && field.Key != "" && field.Supports(geometry) && field.Eligible(result))
                result.TryAdd(field.Key, field.Default);
    }

    static void PreserveGeometry(
        Tags result,
        Feature feature,
        string geometry,
        TagPreset next,
        Document? document
    )
    {
        bool Area(Feature f) => document?.IsArea(f) ?? Osm.IsArea(f);
        if (geometry == "area" && !next.Add.ContainsKey("area"))
        {
            result.Remove("area");
            if (
                next.Geometry.Contains("line")
                || next.Add.Count == 0
                || !Area(feature with { Tags = result })
            )
                result["area"] = "yes";
        }
        if (geometry == "line" && feature.Closed && Area(feature with { Tags = result }))
            result["area"] = "no";
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using Tags = System.Collections.Generic.Dictionary<string, string>;

namespace AtlasForge;

static class SchemaJson
{
    public static JsonElement Prop(this JsonElement x, string name) =>
        x.ValueKind == JsonValueKind.Object && x.TryGetProperty(name, out var v) ? v : default;

    public static string Str(this JsonElement x, string name, string fallback = "") =>
        x.Prop(name) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : fallback;

    public static string[] Strings(this JsonElement x, string name) =>
        x.Prop(name) is { ValueKind: JsonValueKind.Array } v
            ? v.EnumerateArray().Select(i => i.GetString()!).ToArray()
            : [];

    public static Tags TagSet(this JsonElement x, string name) =>
        x.GetProperty(name).EnumerateObject().ToDictionary(i => i.Name, i => i.Value.GetString()!);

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

    public static string Fold(string s)
    {
        var b = new StringBuilder(s.Length);
        foreach (char c in s.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(c))
                b.Append(char.ToLowerInvariant(c));
            else if (
                CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark
                && b.Length > 0
                && b[^1] != ' '
            )
                b.Append(' ');
        return b.ToString().TrimEnd();
    }
}

sealed class PresetField(string id, JsonElement raw, JsonElement lang)
{
    public readonly string Id = id;
    public readonly string Key = raw.Str("key");
    public readonly string Label = lang.Str("label", id);
    public readonly string Type = raw.Str("type");
    public readonly string Default = raw.Str("default");
    public readonly string Hint = lang.Str("placeholder");
    public readonly string Region = raw.Region();
    public readonly string[] Keys = raw.Strings("keys");
    public readonly string[] Options = raw.Strings("options");
    public readonly string[] Geometry = raw.Strings("geometry");

    public bool Supports(string g) => Geometry.Length == 0 || Geometry.Contains(g);

    public string OptionName(string key)
    {
        var options = lang.Prop("options");
        return options.Str(key, options.Prop(key).Str("title", key.Replace('_', ' ')));
    }

    public string SubLabel(string k)
    {
        var part = k.Replace("addr:", "");
        return lang.Prop("types")
            .Str(k, lang.Prop("labels").Str(part, lang.Prop("placeholders").Str(part, OptionName(part))));
    }

    public bool Eligible(Tags tags)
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

sealed partial class TagPreset
{
    public readonly string Id;
    public readonly string Name;
    public readonly string Summary;
    public readonly string Region;
    public readonly string[] Geometry;
    public readonly string[] Fields;
    public readonly string[] More;
    public readonly bool Searchable;
    public readonly Tags Match;
    public readonly Tags Add;
    public readonly Tags Remove;
    readonly double weight;
    readonly string nameKey;
    readonly string tagKey;
    readonly string aliases;
    readonly string terms;
    readonly string idKey;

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

    public double Score(Tags tags)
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

    public override string ToString() => Name;
}

sealed class PresetCatalog
{
    public BrandIndex Brands { get; internal set; } = null!;
    public readonly Version Version;
    public readonly Dictionary<string, TagPreset> Presets = new();
    public readonly Dictionary<string, PresetField> Fields = new();
    public readonly Dictionary<string, string[]> Defaults = new();
    public readonly Dictionary<string, (string Name, string[] Members)> Categories = new();
    readonly Dictionary<string, TagPreset[]> types = new();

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

    public static string Geometry(Document doc, Feature f) =>
        f.Key.Type switch
        {
            Kind.Node => doc.Users(f.Key).Any(k => k.Type == Kind.Way) ? "vertex" : "point",
            Kind.Way => f.Area ? "area" : "line",
            _ => "relation",
        };

    public TagPreset? Match(string geometry, Tags tags)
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

    public Tags Change(Feature feature, string geometry, TagPreset? previous, TagPreset next)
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
        {
            foreach (var (k, v) in previous.Remove)
            {
                if (previous.Protected(k) && !next.Add.ContainsKey(k))
                    continue;
                if (v == "*" || result.GetValueOrDefault(k) == v)
                    result.Remove(k);
            }
            foreach (var a in previous.Fields.Select(id => Fields[id]))
                if (a.Default != "" && a.Supports(geometry) && result.GetValueOrDefault(a.Key) == a.Default)
                    result.Remove(a.Key);
        }
        // A manual or legacy identity may not be in the old preset's removal list.
        if (
            (next.Parent != null || previous?.Parent != null)
            && (
                feature.Tags.TryGetValue("brand", out var oldBrand)
                    && oldBrand != next.Add.GetValueOrDefault("brand")
                || feature.Tags.TryGetValue("brand:wikidata", out var oldId)
                    && oldId != next.Add.GetValueOrDefault("brand:wikidata")
            )
        )
        {
            result.Remove("brand:wikidata");
            result.Remove("brand:wikipedia");
        }
        foreach (var (k, v) in next.Add)
        {
            if (next.Protected(k) && result.ContainsKey(k))
                continue;
            if (v != "*")
                result[k] = v;
            else if (next.Match.ContainsKey(k) || !result.ContainsKey(k))
                result[k] = "yes";
        }
        foreach (var a in next.Fields.Select(id => Fields[id]))
            if (a.Default != "" && a.Key != "" && a.Supports(geometry) && a.Eligible(result))
                result.TryAdd(a.Key, a.Default);
        if (geometry == "area" && !next.Add.ContainsKey("area"))
        {
            result.Remove("area");
            if (
                next.Geometry.Contains("line")
                || next.Add.Count == 0
                || !(feature with { Tags = result }).Area
            )
                result["area"] = "yes";
        }
        if (geometry == "line" && feature.Closed && (feature with { Tags = result }).Area)
            result["area"] = "no";
        return result;
    }
}

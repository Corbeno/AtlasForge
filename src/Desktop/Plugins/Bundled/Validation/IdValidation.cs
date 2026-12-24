using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AtlasForge;

// Adapted from openstreetmap/iD at 60b1af09 (ISC, see THIRD-PARTY.txt).
// modules/osm/{deprecated,tags}.ts and validations/{mutually_exclusive_tags,outdated_tags}.
internal static partial class IdValidation
{
    sealed record Rule(
        [property: JsonPropertyName("old")] Dictionary<string, string> Old,
        [property: JsonPropertyName("replace")] Dictionary<string, string>? Replace
    )
    {
        public string[] Transfers { get; } = Old.Where(p => p.Value == "*").Select(p => p.Key).ToArray();

        public string Resolve(string value, Feature feature) =>
            value.StartsWith('$') ? feature.Get(Transfers[int.Parse(value.AsSpan(1)) - 1]) : value;

        public bool Matches(Feature feature)
        {
            foreach (var (key, expected) in Old)
            {
                var actual = feature.Get(key);
                if (
                    actual.Length == 0
                    || expected != "*"
                        && actual != expected
                        && !(actual.Contains(';') && actual.Split(';').Contains(expected))
                )
                    return false;
            }

            // iD #7843: suppress upgrades that would overwrite an unrelated existing value.
            if (Replace != null)
                foreach (var (key, value) in Replace)
                    if (
                        value != "*"
                        && !Old.ContainsKey(key)
                        && feature.Get(key) is { Length: > 0 } existing
                        && existing != Resolve(value, feature)
                    )
                        return false;
            return true;
        }

        public OsmIssue Issue(Feature feature)
        {
            var old = string.Join(
                ", ",
                Old.Select(p => $"{p.Key}={(p.Value == "*" ? feature.Get(p.Key) : p.Value)}")
            );
            var message = $"Review deprecated {old}.";
            if (Replace is { Count: > 0 })
            {
                var suggested = Replace.Select(p =>
                    p.Value == "*" ? p.Key : $"{p.Key}={Resolve(p.Value, feature)}"
                );
                message += $" Consider {string.Join(", ", suggested)}.";
            }
            return new(feature.Key, "Outdated tags", message, false);
        }
    }

    // Index once by one required pair. Even common keys like amenity only visit matching rules.
    static readonly FrozenDictionary<(string Key, string Value), Rule[]> Rules = Load();

    static FrozenDictionary<(string, string), Rule[]> Load()
    {
        using var stream = typeof(IdValidation).Assembly.GetManifestResourceStream("iD.deprecated.json")!;
        var rules = JsonSerializer.Deserialize<Rule[]>(stream)!;
        return rules
            .GroupBy(r => r.Old.First())
            .ToFrozenDictionary(g => (g.Key.Key, g.Key.Value), g => g.ToArray());
    }

    static readonly (string Negative, string Positive)[] Conflicts =
    [
        ("noname", "name"),
        ("noref", "ref"),
        ("nohousenumber", "addr:housenumber"),
        ("noaddress", "addr:housenumber"),
        ("noaddress", "addr:housename"),
        ("noaddress", "addr:unit"),
        ("addr:nostreet", "addr:street"),
    ];

    public static IEnumerable<OsmIssue> CheckTags(Feature feature)
    {
        var tags = feature.Tags;
        foreach (var (key, value) in tags)
        {
            if (Rules.TryGetValue((key, value), out var exact))
                foreach (var rule in exact)
                    if (rule.Matches(feature))
                        yield return rule.Issue(feature);
            if (value != "*" && Rules.TryGetValue((key, "*"), out var wildcard))
                foreach (var rule in wildcard)
                    if (rule.Matches(feature))
                        yield return rule.Issue(feature);
            if (value.Contains(';'))
                foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
                    if (part != "*" && Rules.TryGetValue((key, part), out var partial))
                        foreach (var rule in partial)
                            if (rule.Matches(feature))
                                yield return rule.Issue(feature);

            if (!key.StartsWith("not:", StringComparison.Ordinal))
                continue;
            var positive = key[4..];
            var excluded = value.Split(';');
            if (tags.TryGetValue(positive, out var actual) && excluded.Contains(actual))
                yield return Conflict(key, positive);
            if (key == "not:name")
                foreach (var (name, text) in tags)
                    if (
                        name.StartsWith("name:", StringComparison.Ordinal)
                        && name.Length > 5
                        && name[5] is >= 'a' and <= 'z'
                        && excluded.Contains(text)
                    )
                        yield return Conflict(key, name);
        }
        if (tags.Count > 1)
            foreach (var (negative, positive) in Conflicts)
                if (tags.TryGetValue(negative, out var value) && value != "no" && tags.ContainsKey(positive))
                    yield return Conflict(negative, positive);
        if (feature.Closed && feature.Get("traffic_calming") == "island" && feature.Get("highway") == "")
            yield return new(
                feature.Key,
                "Outdated tags",
                "Review traffic_calming=island. Consider area:highway=traffic_island.",
                false
            );

        OsmIssue Conflict(string a, string b) =>
            new(feature.Key, "Conflicting tags", $"Check the conflicting tags {a} and {b}.", false);
    }
}

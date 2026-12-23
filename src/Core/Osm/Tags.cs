namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Maximum length of an OSM tag key or value accepted by the editor.</summary>
    public const int MaxTagLength = 255;

    /// <summary>Combine the tags of several features. Conflicting values require an explicit choice.</summary>
    /// <exception cref="InvalidOperationException">A key has different values on two features.</exception>
    public static Dictionary<string, string> MergeTags(IEnumerable<Feature> features)
    {
        var tags = new Dictionary<string, string>();
        var conflicts = new List<string>();
        foreach (var group in features.SelectMany(f => f.Tags).GroupBy(t => t.Key))
        {
            var values = group.Select(t => t.Value).Distinct().ToArray();
            if (values.Length == 1)
                tags[group.Key] = values[0];
            else
                conflicts.Add($"{group.Key} — {string.Join(", ", values.Select(v => $"“{v}”"))}");
        }
        if (conflicts.Count > 0)
            throw new InvalidOperationException(
                "Resolve these conflicting tag values before combining.\n\n"
                    + string.Join("\n", conflicts.Order(StringComparer.Ordinal))
            );
        return tags;
    }

    /// <summary>Reverse the node order and directional tags without modifying the original feature.</summary>
    /// <param name="f">Way or directional point to reverse.</param>
    /// <param name="preserveTravel">Flip explicit one-way travel tags when reorienting a way to join it to another.</param>
    public static Feature Reversed(Feature f, bool preserveTravel)
    {
        string Flip(string s) =>
            s switch
            {
                "left" => "right",
                "right" => "left",
                "forward" => "backward",
                "backward" => "forward",
                "up" => "down",
                "down" => "up",
                _ => s,
            };
        var tags = new Dictionary<string, string>();
        foreach (var (key, value) in f.Tags)
        {
            var name = string.Join(":", key.Split(':').Select(Flip));
            tags[name] = key switch
            {
                "oneway" when preserveTravel => value switch
                {
                    "yes" or "1" or "true" => "-1",
                    "-1" => "yes",
                    _ => value,
                },
                "incline" when value.Length > 0 && (char.IsDigit(value[0]) || value[0] is '-' or '+') =>
                    value.StartsWith('-') ? value[1..] : "-" + value.TrimStart('+'),
                "direction" when int.TryParse(value, out var degrees) => ((degrees + 180) % 360).ToString(),
                "incline" or "direction" or "sidewalk" or "shoulder" or "conveying" => Flip(value),
                _ => value,
            };
        }
        return f with { Nodes = [.. f.Nodes.Reverse()], Tags = tags };
    }
}

using System.Globalization;

namespace AtlasForge.Core;

public static partial class Osm
{
    static readonly string[] TitleKeys =
    [
        "amenity",
        "shop",
        "building",
        "highway",
        "leisure",
        "landuse",
        "natural",
        "railway",
        "tourism",
        "barrier",
    ];

    /// <summary>Use the name, a descriptive tag or the geometry kind. Use Document.Title to include plugin rules.</summary>
    /// <param name="feature">Feature to describe.</param>
    /// <param name="area">Override the area classification for the geometry fallback.</param>
    public static string Describe(Feature feature, bool? area = null)
    {
        if (feature.Get("name") is { Length: > 0 } name)
            return name;
        foreach (var key in TitleKeys)
            if (feature.Tags.TryGetValue(key, out var value))
                return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(
                    (value == "yes" ? key : value).Replace('_', ' ')
                );
        return (area ?? IsArea(feature)) ? "Area" : feature.Key.Type.ToString();
    }
}

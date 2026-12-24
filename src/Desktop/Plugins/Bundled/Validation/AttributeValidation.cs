using System.Text.RegularExpressions;

namespace AtlasForge;

// iD missing_tag, private_data, invalid_format, incompatible_source and suspicious_name.
internal static partial class IdValidation
{
    static bool Descriptive(string key) =>
        key
            is not (
                "area"
                or "attribution"
                or "created_by"
                or "import_uuid"
                or "lat"
                or "latitude"
                or "lon"
                or "longitude"
                or "source"
                or "source_ref"
                or "odbl"
                or "odbl:note"
            )
        && !Metadata().IsMatch(key);

    [GeneratedRegex(
        @"^(description|name|start_date|oneway)(:|$)|^(source(_ref)?|at_bev|geobase|hcpaogis|KSJ2|mvdgis|nvdb|nysgissam|tiger):|:(identifier|ref|ref_id|id)$"
    )]
    private static partial Regex Metadata();

    [GeneratedRegex(
        @"(^amap$|^amap\.com|autonavi|mapabc|高德)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex Amap();

    [GeneratedRegex(@"高德([路山桥街巷]|大道)")]
    private static partial Regex AmapException();

    [GeneratedRegex(@"baidu|mapbar|百度", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Baidu();

    [GeneratedRegex(@"google|\bgoo\.gl\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Google();

    [GeneratedRegex(
        @"(books|drive|sites)\.(google|goo\.gl)|google\s?(books|drive|plus)|esri/Google_(Africa|Open)_Buildings",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex GoogleException();

    [GeneratedRegex(
        """^[^()\\,":;<>@\[\]\s]+@[^()\\,":;<>@\[\].\s]+(?:\.[a-z0-9-]+)*$""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex Email();

    [GeneratedRegex("^name(:[a-zA-Z_-]+)?$")]
    private static partial Regex NameKey();

    static bool Incompatible(string s) =>
        Amap().IsMatch(s) && !AmapException().IsMatch(s)
        || Baidu().IsMatch(s)
        || Google().IsMatch(s) && !GoogleException().IsMatch(s);

    static bool Generic(Feature f, string name)
    {
        if (f.Get("wikidata") != "" || f.Get("brand:wikidata") != "" || f.Get("operator:wikidata") != "")
            return false;
        foreach (var (key, value) in f.Tags)
            if (
                key
                is "aerialway"
                    or "aeroway"
                    or "amenity"
                    or "building"
                    or "craft"
                    or "highway"
                    or "leisure"
                    or "railway"
                    or "man_made"
                    or "office"
                    or "shop"
                    or "tourism"
                    or "waterway"
            )
                if (Matches(key) || Matches(value))
                    return true;
        return false;

        bool Matches(string text) =>
            text.Equals(name, StringComparison.OrdinalIgnoreCase)
            || text.Replace('_', ' ').Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    static bool InvalidUrl(string text) =>
        !Uri.TryCreate(text, UriKind.Absolute, out var url)
        || url.Scheme is not ("http" or "https" or "ftp")
        || url.Host.Length == 0;

    public static IEnumerable<OsmIssue> Attributes(Feature feature, bool referenced)
    {
        var tags = feature.Tags;
        var key = feature.Key;
        if (!referenced && key.Type != Kind.Relation && !tags.Keys.Any(Descriptive))
            yield return new(
                key,
                "Missing feature type",
                "Add a tag describing what this feature represents.",
                false
            );
        if (key.Type == Kind.Way && feature.Get("highway") == "road")
            yield return new(key, "Unknown road type", "Check which highway classification applies.", false);
        if (
            feature.Get("building")
                is "detached"
                    or "farm"
                    or "house"
                    or "houseboat"
                    or "residential"
                    or "semidetached_house"
                    or "static_caravan"
            && tags.Keys.Any(k =>
                k is "phone" or "email" or "fax" or "contact:email" or "contact:fax" or "contact:phone"
            )
            && !tags.Keys.Any(k =>
                k is "amenity" or "craft" or "historic" or "leisure" or "office" or "shop" or "tourism"
            )
        )
            yield return new(
                key,
                "Private contact data",
                "Check for personal contact information on a private residence.",
                false
            );
        foreach (var (name, value) in tags)
        {
            if (string.IsNullOrWhiteSpace(value))
                continue;
            if (name == "source" && value.Split(';', StringSplitOptions.TrimEntries).Any(Incompatible))
                yield return new(
                    key,
                    "Incompatible source",
                    "Review the source tag for imagery or data that may not be usable in OSM.",
                    false
                );
            if (
                name.StartsWith("name", StringComparison.Ordinal)
                && NameKey().IsMatch(name)
                && Generic(feature, value)
            )
                yield return new(
                    key,
                    "Suspicious names",
                    $"Check whether {name} is a real name or just the type of feature.",
                    false
                );
            if (
                name is "email" or "contact:email"
                && value
                    .Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Any(v => !Email().IsMatch(v))
            )
                yield return new(key, "Invalid email", $"Check the format of {name}.", false);
            if (
                name == "image" && value.StartsWith("File:", StringComparison.OrdinalIgnoreCase)
                || name == "wikimedia_commons"
                    && Uri.TryCreate(value, UriKind.Absolute, out var uri)
                    && uri.Host == "commons.wikimedia.org"
            )
                yield return new(
                    key,
                    "Wikimedia Commons",
                    "Use wikimedia_commons with a File: or Category: reference.",
                    false
                );
            else if (
                name
                    is "website"
                        or "url"
                        or "contact:website"
                        or "contact:url"
                        or "source:website"
                        or "source:url"
                        or "image"
                        or "brand:website"
                        or "operator:website"
                        or "network:website"
                        or "website:en"
                        or "website:fr"
                        or "website:menu"
                        or "post_office:website"
                && value.Split(';', StringSplitOptions.TrimEntries).Any(InvalidUrl)
            )
                yield return new(
                    key,
                    "Invalid links",
                    $"Check {name} for a complete URL including the protocol.",
                    false
                );
        }
    }
}

namespace AtlasForge.Core;

public static partial class Osm
{
    /// <summary>Return the point, vertex, line, area or relation geometry used by OSM presets.</summary>
    /// <param name="feature">Object to classify.</param>
    /// <param name="vertex">Whether a parent way references this node.</param>
    /// <param name="area">Use a document's area rule when supplied.</param>
    public static string Geometry(Feature feature, bool vertex = false, bool? area = null) =>
        feature.Key.Type switch
        {
            Kind.Node => vertex ? "vertex" : "point",
            Kind.Way => (area ?? IsArea(feature)) ? "area" : "line",
            _ => "relation",
        };

    /// <summary>Classify a way using standard tags. Use Document.IsArea to include plugin rules.</summary>
    public static bool IsArea(Feature feature) =>
        feature.Closed
        && feature.Get("area") switch
        {
            "yes" => true,
            "no" => false,
            _ => feature.Get("natural") != "coastline"
                && !feature.Tags.Keys.Any(k =>
                    k is "highway" or "barrier" or "railway" or "waterway" or "route" or "power" or "boundary"
                ),
        };

    /// <summary>Check for a building or building part tag, excluding empty values and no.</summary>
    public static bool IsBuilding(Feature feature) =>
        feature.Get("building") is not ("" or "no") || feature.Get("building:part") is not ("" or "no");

    /// <summary>Check for natural=water or a water classification tag.</summary>
    public static bool IsWater(Feature feature) =>
        feature.Get("natural") == "water" || feature.Tags.ContainsKey("water");

    /// <summary>Recognize tree cover mapped as natural wood or managed forest.</summary>
    public static bool IsWoodland(Feature feature) =>
        feature.Get("natural") == "wood" || feature.Get("landuse") == "forest";

    /// <summary>Recognize common woodland, scrub and grass cover tags.</summary>
    public static bool IsVegetated(Feature feature) =>
        IsWoodland(feature)
        || feature.Get("natural") is "grassland" or "scrub"
        || feature.Get("landuse") is "grass" or "meadow";

    /// <summary>Return the highway class without the _link suffix and whether that suffix was present.</summary>
    public static (string Class, bool Link) Highway(Feature feature)
    {
        var value = feature.Get("highway");
        return value.EndsWith("_link", StringComparison.Ordinal) ? (value[..^5], true) : (value, false);
    }

    /// <summary>Check for a path or cycleway designated for both walking and cycling.</summary>
    public static bool IsSharedPath(Feature feature) =>
        feature.Get("foot") == "designated"
        && (
            feature.Get("highway") == "cycleway"
            || feature.Get("highway") == "path" && feature.Get("bicycle") == "designated"
        );
}
